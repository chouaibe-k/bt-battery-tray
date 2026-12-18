// BT Battery Tray - Native Windows System Tray Bluetooth Battery Monitor
// Zero external dependencies. Compiles with built-in .NET Framework 4.x csc.exe (C# 5.0).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BtBatteryTray
{
    internal static class Program
    {
        internal const string AppVersion = "1.4.1";
        private const string MutexName = "Local\\BtBatteryTray_SingleInstance_v1";
        internal static uint ShowFlyoutMessage;

        [STAThread]
        private static void Main(string[] args)
        {
            ShowFlyoutMessage = NativeMethods.RegisterWindowMessage("BtBatteryTray_ShowFlyout_v1");

            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    // Signal running instance to open the battery flyout
                    NativeMethods.PostMessage((IntPtr)NativeMethods.HWND_BROADCAST, ShowFlyoutMessage, IntPtr.Zero, IntPtr.Zero);
                    return;
                }

                bool showOnStart = false;
                bool justUpdated = false;
                if (args != null)
                {
                    for (int i = 0; i < args.Length; i++)
                    {
                        if (string.Equals(args[i], "--welcome", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(args[i], "--show", StringComparison.OrdinalIgnoreCase))
                        {
                            showOnStart = true;
                        }
                        else if (string.Equals(args[i], "--updated", StringComparison.OrdinalIgnoreCase))
                        {
                            justUpdated = true;
                        }
                    }
                }

                NativeMethods.EnableDpiAwareness();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                using (TrayAppContext context = new TrayAppContext(showOnStart, justUpdated))
                {
                    Application.Run(context);
                }
            }
        }
    }

    internal enum DeviceCategory
    {
        Keyboard,
        Mouse,
        Earbuds,
        Headphones,
        Gamepad,
        Other
    }

    internal sealed class BluetoothDeviceInfo
    {
        public Guid ContainerId;
        public string Name;
        public int BatteryPercent;
        public bool IsConnected;
        public DeviceCategory Category;
        public string Transport;
        public DateTime LastUpdated;
        public string InstanceSummary;
        public ulong BluetoothAddress;
        public List<string> RootInstanceIds;
        public bool IsPnpDisabled;

        public BluetoothDeviceInfo()
        {
            RootInstanceIds = new List<string>();
        }

        public bool IsAudioDevice()
        {
            return Category == DeviceCategory.Earbuds || Category == DeviceCategory.Headphones;
        }

        public string GetShortLabel()
        {
            switch (Category)
            {
                case DeviceCategory.Keyboard: return "KB";
                case DeviceCategory.Mouse: return "Mouse";
                case DeviceCategory.Earbuds: return "Buds";
                case DeviceCategory.Headphones: return "Audio";
                case DeviceCategory.Gamepad: return "Pad";
                default:
                    if (string.IsNullOrEmpty(Name)) return "BT";
                    string[] parts = Name.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length > 0 && parts[0].Length <= 8) return parts[0];
                    return Name.Length > 8 ? Name.Substring(0, 8) : Name;
            }
        }

        public string GetCategoryLabel()
        {
            switch (Category)
            {
                case DeviceCategory.Keyboard: return "Keyboard";
                case DeviceCategory.Mouse: return "Mouse";
                case DeviceCategory.Earbuds: return "Earbuds";
                case DeviceCategory.Headphones: return "Audio";
                case DeviceCategory.Gamepad: return "Controller";
                default: return "Bluetooth";
            }
        }
    }

    internal sealed class AppSettings
    {
        public int LowBatteryThreshold;
        public int PollIntervalSeconds;
        public bool ShowDisconnected;
        public bool AutoUpdateEnabled;
        public int AudioIdleDisconnectMinutes;
        public int AudioIdleDefaultVersion;
        public string WatchSourcePath;

        internal static string InstallDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "BtBatteryTray");
            }
        }

        private static string SettingsPath
        {
            get { return Path.Combine(InstallDir, "settings.ini"); }
        }

        public AppSettings()
        {
            LowBatteryThreshold = 20;
            PollIntervalSeconds = 30;
            ShowDisconnected = true;
            AutoUpdateEnabled = true;
            AudioIdleDisconnectMinutes = 7;
            AudioIdleDefaultVersion = 2;
            WatchSourcePath = string.Empty;
        }

        public static AppSettings Load()
        {
            AppSettings settings = new AppSettings();
            int loadedDefaultVer = 0;
            try
            {
                if (!File.Exists(SettingsPath)) return settings;
                string[] lines = File.ReadAllLines(SettingsPath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    int intVal;
                    bool boolVal;
                    if (key == "LowBatteryThreshold" && int.TryParse(val, out intVal))
                    {
                        if (intVal >= 0 && intVal <= 50) settings.LowBatteryThreshold = intVal;
                    }
                    else if (key == "PollIntervalSeconds" && int.TryParse(val, out intVal))
                    {
                        if (intVal >= 10 && intVal <= 600) settings.PollIntervalSeconds = intVal;
                    }
                    else if (key == "AudioIdleDisconnectMinutes" && int.TryParse(val, out intVal))
                    {
                        if (intVal >= 0 && intVal <= 180) settings.AudioIdleDisconnectMinutes = intVal;
                    }
                    else if (key == "AudioIdleDefaultVersion" && int.TryParse(val, out intVal))
                    {
                        loadedDefaultVer = intVal;
                    }
                    else if (key == "ShowDisconnected" && bool.TryParse(val, out boolVal))
                    {
                        settings.ShowDisconnected = boolVal;
                    }
                    else if (key == "AutoUpdateEnabled" && bool.TryParse(val, out boolVal))
                    {
                        settings.AutoUpdateEnabled = boolVal;
                    }
                    else if (key == "WatchSourcePath")
                    {
                        settings.WatchSourcePath = val;
                    }
                }

                // One-time migration from v1.4.0 default (15m) to 7m
                if (loadedDefaultVer < 2)
                {
                    settings.AudioIdleDefaultVersion = 2;
                    if (settings.AudioIdleDisconnectMinutes == 15)
                    {
                        settings.AudioIdleDisconnectMinutes = 7;
                    }
                    settings.Save();
                }
                else
                {
                    settings.AudioIdleDefaultVersion = loadedDefaultVer;
                }
            }
            catch
            {
                // Keep defaults on read error
            }
            return settings;
        }

        public void Save()
        {
            try
            {
                if (!Directory.Exists(InstallDir))
                {
                    Directory.CreateDirectory(InstallDir);
                }
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# BT Battery Tray Settings");
                sb.AppendLine("LowBatteryThreshold=" + LowBatteryThreshold.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("PollIntervalSeconds=" + PollIntervalSeconds.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("AudioIdleDisconnectMinutes=" + AudioIdleDisconnectMinutes.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("AudioIdleDefaultVersion=" + AudioIdleDefaultVersion.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("ShowDisconnected=" + (ShowDisconnected ? "true" : "false"));
                sb.AppendLine("AutoUpdateEnabled=" + (AutoUpdateEnabled ? "true" : "false"));
                if (!string.IsNullOrEmpty(WatchSourcePath))
                {
                    sb.AppendLine("WatchSourcePath=" + WatchSourcePath);
                }
                File.WriteAllText(SettingsPath, sb.ToString(), Encoding.UTF8);
            }
            catch
            {
                // Ignore save errors
            }
        }
    }

    internal static class AutoUpdater
    {
        private const string CloudSourceUrl = "https://raw.githubusercontent.com/chouaibe-k/bt-battery-tray/main/BtBatteryTray.cs";
        private static int _busyFlag;

        public enum UpdateCheckStatus
        {
            Busy,
            UpToDate,
            UpdateApplying,
            Failed
        }

        public static UpdateCheckStatus CheckAndApply(AppSettings settings)
        {
            if (Interlocked.CompareExchange(ref _busyFlag, 1, 0) != 0)
            {
                return UpdateCheckStatus.Busy;
            }

            try
            {
                string installDir = AppSettings.InstallDir;
                if (!Directory.Exists(installDir))
                {
                    Directory.CreateDirectory(installDir);
                }

                string installedSourcePath = Path.Combine(installDir, "BtBatteryTray.cs");
                string currentHash = File.Exists(installedSourcePath)
                    ? ComputeNormalizedSha256(File.ReadAllBytes(installedSourcePath))
                    : string.Empty;

                byte[] candidateBytes = null;

                // Channel 1: Local synced folder (e.g., Google Drive for Desktop)
                if (settings != null && !string.IsNullOrEmpty(settings.WatchSourcePath))
                {
                    try
                    {
                        if (File.Exists(settings.WatchSourcePath))
                        {
                            byte[] localBytes = File.ReadAllBytes(settings.WatchSourcePath);
                            if (IsValidSource(localBytes))
                            {
                                string localHash = ComputeNormalizedSha256(localBytes);
                                if (currentHash.Length > 0 && localHash != currentHash)
                                {
                                    candidateBytes = localBytes;
                                }
                            }
                        }
                    }
                    catch
                    {
                        // Fall through to cloud channel
                    }
                }

                // Channel 2: Cloud update channel (GitHub raw HTTPS)
                if (candidateBytes == null)
                {
                    byte[] remoteBytes = DownloadCloudSource();
                    if (remoteBytes == null)
                    {
                        return UpdateCheckStatus.Failed;
                    }
                    if (!IsValidSource(remoteBytes))
                    {
                        return UpdateCheckStatus.Failed;
                    }
                    string remoteHash = ComputeNormalizedSha256(remoteBytes);
                    if (currentHash.Length == 0)
                    {
                        // First-run baseline capture without unnecessary restart
                        File.WriteAllBytes(installedSourcePath, remoteBytes);
                        return UpdateCheckStatus.UpToDate;
                    }
                    if (remoteHash == currentHash)
                    {
                        return UpdateCheckStatus.UpToDate;
                    }
                    candidateBytes = remoteBytes;
                }

                // Compile candidate silently into BtBatteryTray.new.exe before touching running exe
                string cscPath = FindCscCompiler();
                if (string.IsNullOrEmpty(cscPath))
                {
                    return UpdateCheckStatus.Failed;
                }

                string stagedSource = Path.Combine(installDir, "BtBatteryTray.new.cs");
                string stagedExe = Path.Combine(installDir, "BtBatteryTray.new.exe");
                File.WriteAllBytes(stagedSource, candidateBytes);
                if (File.Exists(stagedExe))
                {
                    try { File.Delete(stagedExe); } catch { }
                }

                if (!CompileSource(cscPath, stagedSource, stagedExe))
                {
                    return UpdateCheckStatus.Failed;
                }

                FileInfo fi = new FileInfo(stagedExe);
                if (!fi.Exists || fi.Length < 15000)
                {
                    return UpdateCheckStatus.Failed;
                }

                // Save updated source so next check matches hash
                File.WriteAllBytes(installedSourcePath, candidateBytes);
                try { File.Delete(stagedSource); } catch { }

                LaunchSilentSwapper(stagedExe, Application.ExecutablePath);
                return UpdateCheckStatus.UpdateApplying;
            }
            catch
            {
                return UpdateCheckStatus.Failed;
            }
            finally
            {
                Interlocked.Exchange(ref _busyFlag, 0);
            }
        }

        private static byte[] DownloadCloudSource()
        {
            try
            {
                // Enable TLS 1.2 (3072) on .NET Framework 4.x
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls;
            }
            catch
            {
            }

            try
            {
                using (WebClient wc = new WebClient())
                {
                    wc.Headers.Add("User-Agent", "BtBatteryTray/" + Program.AppVersion);
                    wc.Headers.Add("Cache-Control", "no-cache");
                    string url = CloudSourceUrl + "?t=" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture);
                    return wc.DownloadData(url);
                }
            }
            catch
            {
                return null;
            }
        }

        private static bool IsValidSource(byte[] raw)
        {
            if (raw == null || raw.Length < 5000 || raw.Length > 500000) return false;
            string text = Encoding.UTF8.GetString(raw);
            return text.Contains("// BT Battery Tray") &&
                   text.Contains("namespace BtBatteryTray") &&
                   text.Contains("internal static class Program");
        }

        private static string ComputeNormalizedSha256(byte[] raw)
        {
            // Normalize CRLF/LF so Windows vs Linux line endings produce identical hashes
            string normalized = Encoding.UTF8.GetString(raw).Replace("\r\n", "\n");
            byte[] normBytes = Encoding.UTF8.GetBytes(normalized);
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(normBytes);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }

        private static string FindCscCompiler()
        {
            string windir = Environment.GetEnvironmentVariable("WINDIR");
            if (string.IsNullOrEmpty(windir)) windir = "C:\\Windows";
            string[] candidates = new string[]
            {
                Path.Combine(windir, "Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe"),
                Path.Combine(windir, "Microsoft.NET\\Framework\\v4.0.30319\\csc.exe")
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i])) return candidates[i];
            }
            return null;
        }

        private static bool CompileSource(string cscPath, string sourcePath, string outExePath)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = cscPath;
            psi.Arguments = string.Format(
                CultureInfo.InvariantCulture,
                "/nologo /target:winexe /optimize+ /utf8output /r:System.Windows.Forms.dll /r:System.Drawing.dll \"/out:{0}\" \"{1}\"",
                outExePath,
                sourcePath);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;

            using (Process p = Process.Start(psi))
            {
                if (p == null) return false;
                if (!p.WaitForExit(30000))
                {
                    try { p.Kill(); } catch { }
                    return false;
                }
                return p.ExitCode == 0;
            }
        }

        private static void LaunchSilentSwapper(string newExe, string targetExe)
        {
            string psScript = string.Format(
                CultureInfo.InvariantCulture,
                "Start-Sleep -Milliseconds 800; " +
                "for ($i=0; $i -lt 20; $i++) {{ " +
                "  try {{ Move-Item -Force -LiteralPath '{0}' -Destination '{1}'; break }} " +
                "  catch {{ Start-Sleep -Milliseconds 250 }} " +
                "}}; " +
                "Start-Process -FilePath '{1}' -ArgumentList '--updated'",
                newExe.Replace("'", "''"),
                targetExe.Replace("'", "''"));

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = "powershell.exe";
            psi.Arguments = "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -Command \"" + psScript.Replace("\"", "\\\"") + "\"";
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            Process.Start(psi);
        }

        public static void UninstallSelf()
        {
            StartupHelper.SetEnabled(false);

            string installDir = AppSettings.InstallDir;
            string shortcutPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                "BT Battery Tray.lnk");

            string psScript = string.Format(
                CultureInfo.InvariantCulture,
                "Start-Sleep -Milliseconds 700; " +
                "Remove-Item -LiteralPath '{0}' -Force -ErrorAction SilentlyContinue; " +
                "Remove-Item -LiteralPath '{1}' -Recurse -Force -ErrorAction SilentlyContinue",
                shortcutPath.Replace("'", "''"),
                installDir.Replace("'", "''"));

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = "powershell.exe";
            psi.Arguments = "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -Command \"" + psScript.Replace("\"", "\\\"") + "\"";
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            Process.Start(psi);
        }
    }

    internal static class StartupHelper
    {
        private const string RunKeyPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
        private const string AppValueName = "BtBatteryTray";

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AppValueName);
                    return val != null && val.ToString().Trim().Length > 0;
                }
            }
            catch
            {
                return false;
            }
        }

        public static void SetEnabled(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key == null) return;
                    if (enable)
                    {
                        key.SetValue(AppValueName, "\"" + Application.ExecutablePath + "\"");
                    }
                    else
                    {
                        if (key.GetValue(AppValueName) != null)
                        {
                            key.DeleteValue(AppValueName, false);
                        }
                    }
                }
            }
            catch
            {
                // Ignore registry access failures
            }
        }
    }

    internal static class ThemeHelper
    {
        public static bool IsSystemLightTheme()
        {
            return ReadThemeValue("SystemUsesLightTheme", false);
        }

        public static bool IsAppsLightTheme()
        {
            return ReadThemeValue("AppsUseLightTheme", false);
        }

        private static bool ReadThemeValue(string valueName, bool fallback)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", false))
                {
                    if (key == null) return fallback;
                    object val = key.GetValue(valueName);
                    if (val is int)
                    {
                        return ((int)val) != 0;
                    }
                }
            }
            catch
            {
            }
            return fallback;
        }
    }

    internal static class NativeMethods
    {
        internal const uint DIGCF_PRESENT = 0x00000002;
        internal const uint DIGCF_ALLCLASSES = 0x00000004;
        internal const uint DN_STARTED = 0x00000008;
        internal const int ERROR_INSUFFICIENT_BUFFER = 122;

        internal const int HWND_BROADCAST = 0xFFFF;
        internal const int WM_DEVICECHANGE = 0x0219;
        internal const int DBT_DEVNODES_CHANGED = 0x0007;

        internal const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        internal const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        internal const int DWMWCP_ROUND = 2;

        [StructLayout(LayoutKind.Sequential)]
        internal struct SP_DEVINFO_DATA
        {
            public uint cbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct DEVPROPKEY
        {
            public Guid fmtid;
            public uint pid;

            public DEVPROPKEY(string guidString, uint propertyId)
            {
                fmtid = new Guid(guidString);
                pid = propertyId;
            }
        }

        // Standard Windows PnP & Bluetooth DEVPKEY definitions
        internal static readonly DEVPROPKEY DEVPKEY_Device_DeviceDesc =
            new DEVPROPKEY("a45c254e-df1c-4efd-8020-67d146a850e0", 2);
        internal static readonly DEVPROPKEY DEVPKEY_Device_HardwareIds =
            new DEVPROPKEY("a45c254e-df1c-4efd-8020-67d146a850e0", 3);
        internal static readonly DEVPROPKEY DEVPKEY_Device_Service =
            new DEVPROPKEY("a45c254e-df1c-4efd-8020-67d146a850e0", 6);
        internal static readonly DEVPROPKEY DEVPKEY_Device_Class =
            new DEVPROPKEY("a45c254e-df1c-4efd-8020-67d146a850e0", 9);
        internal static readonly DEVPROPKEY DEVPKEY_Device_FriendlyName =
            new DEVPROPKEY("a45c254e-df1c-4efd-8020-67d146a850e0", 14);
        internal static readonly DEVPROPKEY DEVPKEY_Device_ContainerId =
            new DEVPROPKEY("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c", 2);
        internal static readonly DEVPROPKEY DEVPKEY_Device_IsConnected =
            new DEVPROPKEY("83da6326-97a6-4088-9453-a1923f573b29", 15);
        internal const uint CM_PROB_DISABLED = 22;

        internal static readonly DEVPROPKEY DEVPKEY_Bluetooth_Battery =
            new DEVPROPKEY("104ea319-6ee2-4701-bd47-8ddbf425bbe5", 2);
        internal static readonly DEVPROPKEY DEVPKEY_Bluetooth_DeviceAddress =
            new DEVPROPKEY("2bd67d8b-8beb-48d5-87e0-6cda3428040a", 1);
        internal static readonly DEVPROPKEY DEVPKEY_Bluetooth_ClassOfDevice =
            new DEVPROPKEY("2bd67d8b-8beb-48d5-87e0-6cda3428040a", 4);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr SetupDiGetClassDevs(
            IntPtr ClassGuid,
            string Enumerator,
            IntPtr hwndParent,
            uint Flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        internal static extern bool SetupDiEnumDeviceInfo(
            IntPtr DeviceInfoSet,
            uint MemberIndex,
            ref SP_DEVINFO_DATA DeviceInfoData);

        [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDevicePropertyW", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern bool SetupDiGetDeviceProperty(
            IntPtr DeviceInfoSet,
            ref SP_DEVINFO_DATA DeviceInfoData,
            ref DEVPROPKEY PropertyKey,
            out uint PropertyType,
            byte[] PropertyBuffer,
            uint PropertyBufferSize,
            out uint RequiredSize,
            uint Flags);

        [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInstanceIdW", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern bool SetupDiGetDeviceInstanceId(
            IntPtr DeviceInfoSet,
            ref SP_DEVINFO_DATA DeviceInfoData,
            StringBuilder DeviceInstanceId,
            uint DeviceInstanceIdSize,
            out uint RequiredSize);

        [DllImport("setupapi.dll", SetLastError = true)]
        internal static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

        [DllImport("cfgmgr32.dll")]
        internal static extern uint CM_Get_DevNode_Status(
            out uint pulStatus,
            out uint pulProblemNumber,
            uint dnDevInst,
            uint ulFlags);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern uint RegisterWindowMessage(string lpString);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("dwmapi.dll", PreserveSig = true)]
        internal static extern int DwmSetWindowAttribute(
            IntPtr hwnd,
            int dwAttribute,
            ref int pvAttribute,
            int cbAttribute);

        internal static void EnableDpiAwareness()
        {
            try
            {
                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4
                if (!SetProcessDpiAwarenessContext(new IntPtr(-4)))
                {
                    SetProcessDPIAware();
                }
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }
        }
    }

    internal static class BluetoothBatteryScanner
    {
        private sealed class ContainerAggregate
        {
            public Guid ContainerId;
            public string RootDevName;
            public string BestFallbackName;
            public bool HasBattery;
            public int BatteryPercent;
            public bool BatteryFromConnectedNode;
            public bool HasRootConnectedProp;
            public bool RootConnected;
            public bool AnyNodeConnected;
            public bool AnyNodeStarted;
            public bool IsBle;
            public bool IsClassic;
            public uint ClassOfDevice;
            public ulong BluetoothAddress;
            public bool IsPnpDisabled;
            public bool HasHidKeyboard;
            public bool HasHidMouse;
            public bool HasHidGamepad;
            public bool HasAudioProfile;
            public List<string> RootInstanceIds;
            public List<string> NodeSummaries;

            public ContainerAggregate(Guid id)
            {
                ContainerId = id;
                BatteryPercent = -1;
                RootInstanceIds = new List<string>();
                NodeSummaries = new List<string>();
            }
        }

        private static readonly string[] GenericNames = new string[]
        {
            "battery service",
            "device information service",
            "generic access profile",
            "generic attribute profile",
            "bluetooth low energy gatt",
            "bluetooth device",
            "microsoft bluetooth",
            "human interface device",
            "hid-compliant",
            "avrcp transport",
            "hands-free ag",
            "bluetooth le generic attribute",
            "service discovery service"
        };

        private static readonly string[] StripSuffixes = new string[]
        {
            " Hands-Free AG Audio",
            " Hands-Free AG",
            " Hands-Free Audio",
            " Hands-Free",
            " Avrcp Transport",
            " Stereo",
            " - Hands-Free",
            " - Stereo"
        };

        public static List<BluetoothDeviceInfo> Scan(out string diagnosticReport)
        {
            Dictionary<Guid, ContainerAggregate> containers = new Dictionary<Guid, ContainerAggregate>();

            // Scan Bluetooth Classic, BLE, and BLE GATT service nodes
            ScanEnumerator("BTHENUM", false, containers);
            ScanEnumerator("BTHLE", true, containers);
            ScanEnumerator("BTHLEDEVICE", true, containers);

            // Enrich discovered Bluetooth containers with HID type info (keyboard/mouse/gamepad)
            if (containers.Count > 0)
            {
                EnrichFromHid(containers);
            }

            DateTime now = DateTime.Now;
            List<BluetoothDeviceInfo> results = new List<BluetoothDeviceInfo>();
            StringBuilder diag = new StringBuilder();
            diag.AppendLine("BT Battery Tray Diagnostic Report - " + now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            diag.AppendLine("Discovered Bluetooth containers: " + containers.Count.ToString(CultureInfo.InvariantCulture));
            diag.AppendLine(new string('-', 60));

            foreach (KeyValuePair<Guid, ContainerAggregate> kv in containers)
            {
                ContainerAggregate agg = kv.Value;
                string cleanName = ResolveName(agg);
                bool isConnected = !agg.IsPnpDisabled && ResolveConnected(agg);
                DeviceCategory category = ResolveCategory(agg, cleanName);
                string transport = agg.IsBle ? "BLE" : (agg.IsClassic ? "Classic" : "BT");

                diag.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "[{0}] Name=\"{1}\" Battery={2} Connected={3} Disabled={4} Addr=0x{5:X12} Category={6} Transport={7} CoD=0x{8:X}",
                    agg.ContainerId,
                    cleanName,
                    agg.HasBattery ? (agg.BatteryPercent.ToString(CultureInfo.InvariantCulture) + "%") : "N/A",
                    isConnected ? "Yes" : "No",
                    agg.IsPnpDisabled ? "Yes" : "No",
                    agg.BluetoothAddress,
                    category,
                    transport,
                    agg.ClassOfDevice));

                for (int i = 0; i < agg.NodeSummaries.Count; i++)
                {
                    diag.AppendLine("    " + agg.NodeSummaries[i]);
                }

                if (!agg.HasBattery) continue;

                BluetoothDeviceInfo info = new BluetoothDeviceInfo();
                info.ContainerId = agg.ContainerId;
                info.Name = cleanName;
                info.BatteryPercent = agg.BatteryPercent;
                info.IsConnected = isConnected;
                info.Category = category;
                info.Transport = transport;
                info.LastUpdated = now;
                info.BluetoothAddress = agg.BluetoothAddress;
                info.IsPnpDisabled = agg.IsPnpDisabled;
                info.RootInstanceIds = new List<string>(agg.RootInstanceIds);
                info.InstanceSummary = string.Join("; ", agg.NodeSummaries.ToArray());
                results.Add(info);
            }

            // Sort: Connected devices first, then lowest battery first, then alphabetical
            results.Sort(delegate(BluetoothDeviceInfo a, BluetoothDeviceInfo b)
            {
                if (a.IsConnected != b.IsConnected)
                {
                    return a.IsConnected ? -1 : 1;
                }
                int cmp = a.BatteryPercent.CompareTo(b.BatteryPercent);
                if (cmp != 0) return cmp;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            diagnosticReport = diag.ToString();
            return results;
        }

        private static void ScanEnumerator(string enumerator, bool isBleEnumerator, Dictionary<Guid, ContainerAggregate> containers)
        {
            IntPtr hDevInfo = NativeMethods.SetupDiGetClassDevs(
                IntPtr.Zero,
                enumerator,
                IntPtr.Zero,
                NativeMethods.DIGCF_ALLCLASSES);

            if (hDevInfo == IntPtr.Zero || hDevInfo.ToInt64() == -1) return;

            try
            {
                NativeMethods.SP_DEVINFO_DATA devData = new NativeMethods.SP_DEVINFO_DATA();
                devData.cbSize = (uint)Marshal.SizeOf(typeof(NativeMethods.SP_DEVINFO_DATA));

                for (uint index = 0; NativeMethods.SetupDiEnumDeviceInfo(hDevInfo, index, ref devData); index++)
                {
                    Guid containerId;
                    if (!TryGetGuidProperty(hDevInfo, ref devData, NativeMethods.DEVPKEY_Device_ContainerId, out containerId))
                    {
                        continue;
                    }
                    if (containerId == Guid.Empty) continue;

                    string instanceId = GetInstanceId(hDevInfo, ref devData);
                    string friendlyName = GetStringProperty(hDevInfo, ref devData, NativeMethods.DEVPKEY_Device_FriendlyName);
                    string deviceDesc = GetStringProperty(hDevInfo, ref devData, NativeMethods.DEVPKEY_Device_DeviceDesc);
                    string service = GetStringProperty(hDevInfo, ref devData, NativeMethods.DEVPKEY_Device_Service);
                    string btAddrStr = GetStringProperty(hDevInfo, ref devData, NativeMethods.DEVPKEY_Bluetooth_DeviceAddress);

                    bool isRootDevNode = IsRootDeviceNode(instanceId);
                    bool hasConnectedProp;
                    bool isNodeConnected = TryGetBoolProperty(hDevInfo, ref devData, NativeMethods.DEVPKEY_Device_IsConnected, out hasConnectedProp);

                    bool isNodeDisabled;
                    bool isNodeStarted = GetDevNodeState(devData.DevInst, out isNodeDisabled);

                    int batteryValue;
                    bool hasBattery = TryGetBatteryProperty(hDevInfo, ref devData, out batteryValue);

                    uint cod;
                    bool hasCod = TryGetUInt32Property(hDevInfo, ref devData, NativeMethods.DEVPKEY_Bluetooth_ClassOfDevice, out cod);

                    ContainerAggregate agg;
                    if (!containers.TryGetValue(containerId, out agg))
                    {
                        agg = new ContainerAggregate(containerId);
                        containers[containerId] = agg;
                    }

                    if (isBleEnumerator) agg.IsBle = true;
                    else agg.IsClassic = true;

                    if (hasCod && cod != 0 && agg.ClassOfDevice == 0)
                    {
                        agg.ClassOfDevice = cod;
                    }

                    if (agg.BluetoothAddress == 0)
                    {
                        ulong parsedAddr = ParseBluetoothAddress(btAddrStr, instanceId);
                        if (parsedAddr != 0) agg.BluetoothAddress = parsedAddr;
                    }

                    if (isRootDevNode)
                    {
                        if (!string.IsNullOrEmpty(instanceId) && !agg.RootInstanceIds.Contains(instanceId))
                        {
                            agg.RootInstanceIds.Add(instanceId);
                        }
                        if (isNodeDisabled)
                        {
                            agg.IsPnpDisabled = true;
                        }
                        if (!string.IsNullOrEmpty(friendlyName) && !IsGenericName(friendlyName))
                        {
                            if (string.IsNullOrEmpty(agg.RootDevName))
                            {
                                agg.RootDevName = friendlyName.Trim();
                            }
                        }
                        if (hasConnectedProp)
                        {
                            agg.HasRootConnectedProp = true;
                            if (isNodeConnected) agg.RootConnected = true;
                        }
                    }

                    if (hasConnectedProp && isNodeConnected)
                    {
                        agg.AnyNodeConnected = true;
                    }

                    if (isNodeStarted)
                    {
                        agg.AnyNodeStarted = true;
                    }

                    // Track fallback name if no root name exists
                    string candidateName = !string.IsNullOrEmpty(friendlyName) ? friendlyName : deviceDesc;
                    if (!string.IsNullOrEmpty(candidateName) && !IsGenericName(candidateName))
                    {
                        string cleaned = CleanDeviceName(candidateName);
                        if (!string.IsNullOrEmpty(cleaned))
                        {
                            if (string.IsNullOrEmpty(agg.BestFallbackName) ||
                                (cleaned.Length < agg.BestFallbackName.Length && cleaned.Length >= 3))
                            {
                                agg.BestFallbackName = cleaned;
                            }
                        }
                    }

                    // Detect audio profiles from instanceId / service / name
                    string upperInst = instanceId.ToUpperInvariant();
                    if (upperInst.Contains("0000111E") || upperInst.Contains("0000110B") ||
                        upperInst.Contains("00001108") || upperInst.Contains("0000110E") ||
                        (!string.IsNullOrEmpty(service) && service.ToLowerInvariant().Contains("bthhf")))
                    {
                        agg.HasAudioProfile = true;
                    }

                    if (hasBattery)
                    {
                        // Prefer battery reading from an actively connected node if multiple exist
                        if (!agg.HasBattery || (isNodeConnected && !agg.BatteryFromConnectedNode))
                        {
                            agg.HasBattery = true;
                            agg.BatteryPercent = batteryValue;
                            agg.BatteryFromConnectedNode = isNodeConnected;
                        }
                    }

                    if (agg.NodeSummaries.Count < 8)
                    {
                        agg.NodeSummaries.Add(string.Format(
                            CultureInfo.InvariantCulture,
                            "{0} | Name=\"{1}\" | Bat={2} | Conn={3} | Started={4} | Disabled={5}",
                            instanceId,
                            string.IsNullOrEmpty(friendlyName) ? deviceDesc : friendlyName,
                            hasBattery ? batteryValue.ToString(CultureInfo.InvariantCulture) : "-",
                            hasConnectedProp ? (isNodeConnected ? "T" : "F") : "-",
                            isNodeStarted ? "T" : "F",
                            isNodeDisabled ? "T" : "F"));
                    }
                }
            }
            finally
            {
                NativeMethods.SetupDiDestroyDeviceInfoList(hDevInfo);
            }
        }

        private static void EnrichFromHid(Dictionary<Guid, ContainerAggregate> containers)
        {
            IntPtr hDevInfo = NativeMethods.SetupDiGetClassDevs(
                IntPtr.Zero,
                "HID",
                IntPtr.Zero,
                NativeMethods.DIGCF_ALLCLASSES | NativeMethods.DIGCF_PRESENT);

            if (hDevInfo == IntPtr.Zero || hDevInfo.ToInt64() == -1) return;

            try
            {
                NativeMethods.SP_DEVINFO_DATA devData = new NativeMethods.SP_DEVINFO_DATA();
                devData.cbSize = (uint)Marshal.SizeOf(typeof(NativeMethods.SP_DEVINFO_DATA));

                for (uint index = 0; NativeMethods.SetupDiEnumDeviceInfo(hDevInfo, index, ref devData); index++)
                {
                    Guid containerId;
                    if (!TryGetGuidProperty(hDevInfo, ref devData, NativeMethods.DEVPKEY_Device_ContainerId, out containerId))
                    {
                        continue;
                    }

                    ContainerAggregate agg;
                    if (!containers.TryGetValue(containerId, out agg))
                    {
                        continue;
                    }

                    string devClass = (GetStringProperty(hDevInfo, ref devData, NativeMethods.DEVPKEY_Device_Class) ?? "").ToLowerInvariant();
                    string service = (GetStringProperty(hDevInfo, ref devData, NativeMethods.DEVPKEY_Device_Service) ?? "").ToLowerInvariant();
                    string desc = (GetStringProperty(hDevInfo, ref devData, NativeMethods.DEVPKEY_Device_DeviceDesc) ?? "").ToLowerInvariant();

                    if (devClass == "keyboard" || service == "kbdhid" || desc.Contains("keyboard"))
                    {
                        agg.HasHidKeyboard = true;
                    }
                    if (devClass == "mouse" || service == "mouhid" || desc.Contains("mouse"))
                    {
                        agg.HasHidMouse = true;
                    }
                    if (desc.Contains("game controller") || desc.Contains("gamepad") || service.Contains("xinput"))
                    {
                        agg.HasHidGamepad = true;
                    }
                }
            }
            finally
            {
                NativeMethods.SetupDiDestroyDeviceInfoList(hDevInfo);
            }
        }

        private static bool IsRootDeviceNode(string instanceId)
        {
            if (string.IsNullOrEmpty(instanceId)) return false;
            string upper = instanceId.ToUpperInvariant();
            return upper.StartsWith("BTHENUM\\DEV_") || upper.StartsWith("BTHLE\\DEV_");
        }

        private static bool IsGenericName(string name)
        {
            string lower = name.Trim().ToLowerInvariant();
            if (lower.Length == 0) return true;
            for (int i = 0; i < GenericNames.Length; i++)
            {
                if (lower.Contains(GenericNames[i])) return true;
            }
            return false;
        }

        private static string CleanDeviceName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            string s = raw.Trim();
            for (int i = 0; i < StripSuffixes.Length; i++)
            {
                if (s.EndsWith(StripSuffixes[i], StringComparison.OrdinalIgnoreCase))
                {
                    s = s.Substring(0, s.Length - StripSuffixes[i].Length).Trim();
                }
            }
            return s;
        }

        private static string ResolveName(ContainerAggregate agg)
        {
            if (!string.IsNullOrEmpty(agg.RootDevName))
            {
                return CleanDeviceName(agg.RootDevName);
            }
            if (!string.IsNullOrEmpty(agg.BestFallbackName))
            {
                return agg.BestFallbackName;
            }
            return "Bluetooth Device";
        }

        private static bool ResolveConnected(ContainerAggregate agg)
        {
            if (agg.HasRootConnectedProp)
            {
                return agg.RootConnected || agg.BatteryFromConnectedNode;
            }
            if (agg.AnyNodeConnected)
            {
                return true;
            }
            return agg.AnyNodeStarted;
        }

        private static DeviceCategory ResolveCategory(ContainerAggregate agg, string name)
        {
            string lower = (name ?? "").ToLowerInvariant();

            // 1. Explicit name clues for earbuds / headphones / keyboard / mouse / gamepad
            if (ContainsAny(lower, new string[] {
                "earbud", "buds", "airpod", "pods", "earphone", "tws", "wf-", "freebuds",
                "earfun", "jabra elite", "beats fit", "beats studio buds", "liberty ",
                "pixel buds", "nothing ear", "linkbuds", "bose quietcomfort earbuds", "soundpeats"
            }))
            {
                return DeviceCategory.Earbuds;
            }

            if (ContainsAny(lower, new string[] {
                "keyboard", "kbd", "keychron", "mx keys", "k380", "k780", "k480", "k810",
                "craft", "hhkb", "nuphy", "anne pro", "magic keyboard", "ergo k860", "pop keys"
            }))
            {
                return DeviceCategory.Keyboard;
            }

            if (ContainsAny(lower, new string[] {
                "mouse", "mx master", "mx anywhere", "mx vertical", "mx ergo", "m720", "m590",
                "m650", "pebble", "g304", "g305", "g502", "g604", "superlight", "deathadder",
                "basilisk", "viper", "orochi", "trackball", "trackpad", "lift ", "arc touch"
            }))
            {
                return DeviceCategory.Mouse;
            }

            if (ContainsAny(lower, new string[] {
                "controller", "gamepad", "xbox", "dualsense", "dualshock", "8bitdo", "joy-con", "pro controller"
            }))
            {
                return DeviceCategory.Gamepad;
            }

            if (ContainsAny(lower, new string[] {
                "headphone", "headset", "wh-", "quietcomfort", "qc35", "qc45", "soundcore",
                "momentum", "arctis", "major ", "monitor ", "beats studio", "beats solo",
                "airpods max", "bose 700", "hd 450", "space q45", "life q"
            }))
            {
                return DeviceCategory.Headphones;
            }

            // 2. HID stack driver class (highly reliable for BLE keyboards and mice!)
            if (agg.HasHidKeyboard && !agg.HasHidMouse) return DeviceCategory.Keyboard;
            if (agg.HasHidMouse && !agg.HasHidKeyboard) return DeviceCategory.Mouse;
            if (agg.HasHidGamepad) return DeviceCategory.Gamepad;

            // 3. Bluetooth Class of Device (CoD) bitmask
            if (agg.ClassOfDevice != 0)
            {
                uint major = (agg.ClassOfDevice >> 8) & 0x1F;
                uint minor = (agg.ClassOfDevice >> 2) & 0x3F;
                if (major == 0x05) // Peripheral
                {
                    if ((minor & 0x10) != 0 && (minor & 0x20) == 0) return DeviceCategory.Keyboard;
                    if ((minor & 0x20) != 0 && (minor & 0x10) == 0) return DeviceCategory.Mouse;
                    uint sub = minor & 0x0F;
                    if (sub == 0x01 || sub == 0x02) return DeviceCategory.Gamepad;
                    if ((minor & 0x10) != 0) return DeviceCategory.Keyboard;
                }
                else if (major == 0x04) // Audio/Video
                {
                    // Minor 0x01 = Wearable Headset, 0x06 = Headphones
                    if (minor == 0x01) return DeviceCategory.Earbuds;
                    return DeviceCategory.Headphones;
                }
            }

            if (agg.HasHidKeyboard) return DeviceCategory.Keyboard;
            if (agg.HasHidMouse) return DeviceCategory.Mouse;
            if (agg.HasAudioProfile) return DeviceCategory.Earbuds;

            return DeviceCategory.Other;
        }

        private static bool ContainsAny(string haystack, string[] needles)
        {
            for (int i = 0; i < needles.Length; i++)
            {
                if (haystack.Contains(needles[i])) return true;
            }
            return false;
        }

        private static bool GetDevNodeState(uint devInst, out bool isDisabled)
        {
            isDisabled = false;
            uint status;
            uint problem;
            uint cr = NativeMethods.CM_Get_DevNode_Status(out status, out problem, devInst, 0);
            if (cr != 0) return false;
            isDisabled = (problem == NativeMethods.CM_PROB_DISABLED);
            return (status & NativeMethods.DN_STARTED) != 0;
        }

        private static ulong ParseBluetoothAddress(string btAddrProp, string instanceId)
        {
            ulong parsed;
            if (!string.IsNullOrEmpty(btAddrProp))
            {
                string cleaned = btAddrProp.Replace(":", "").Replace("-", "").Trim();
                if (cleaned.Length == 12 && ulong.TryParse(cleaned, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out parsed) && parsed != 0)
                {
                    return parsed;
                }
            }

            if (!string.IsNullOrEmpty(instanceId))
            {
                string upper = instanceId.ToUpperInvariant();
                int idx = upper.IndexOf("DEV_", StringComparison.Ordinal);
                if (idx >= 0 && idx + 16 <= upper.Length)
                {
                    string hex = upper.Substring(idx + 4, 12);
                    if (ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out parsed) && parsed != 0)
                    {
                        return parsed;
                    }
                }
            }
            return 0;
        }

        private static string GetInstanceId(IntPtr hDevInfo, ref NativeMethods.SP_DEVINFO_DATA devData)
        {
            StringBuilder sb = new StringBuilder(512);
            uint req;
            if (NativeMethods.SetupDiGetDeviceInstanceId(hDevInfo, ref devData, sb, (uint)sb.Capacity, out req))
            {
                return sb.ToString();
            }
            return string.Empty;
        }

        private static byte[] GetRawProperty(IntPtr hDevInfo, ref NativeMethods.SP_DEVINFO_DATA devData, NativeMethods.DEVPROPKEY key, out uint propType)
        {
            propType = 0;
            uint requiredSize;
            byte[] buffer = new byte[256];
            if (NativeMethods.SetupDiGetDeviceProperty(hDevInfo, ref devData, ref key, out propType, buffer, (uint)buffer.Length, out requiredSize, 0))
            {
                byte[] exact = new byte[requiredSize];
                Buffer.BlockCopy(buffer, 0, exact, 0, (int)requiredSize);
                return exact;
            }

            int err = Marshal.GetLastWin32Error();
            if (err == NativeMethods.ERROR_INSUFFICIENT_BUFFER && requiredSize > 0 && requiredSize < 65536)
            {
                buffer = new byte[requiredSize];
                if (NativeMethods.SetupDiGetDeviceProperty(hDevInfo, ref devData, ref key, out propType, buffer, (uint)buffer.Length, out requiredSize, 0))
                {
                    return buffer;
                }
            }
            return null;
        }

        private static string GetStringProperty(IntPtr hDevInfo, ref NativeMethods.SP_DEVINFO_DATA devData, NativeMethods.DEVPROPKEY key)
        {
            uint propType;
            byte[] data = GetRawProperty(hDevInfo, ref devData, key, out propType);
            if (data == null || data.Length < 2) return null;
            string s = Encoding.Unicode.GetString(data);
            int nullIdx = s.IndexOf('\0');
            if (nullIdx >= 0) s = s.Substring(0, nullIdx);
            return s.Trim();
        }

        private static bool TryGetGuidProperty(IntPtr hDevInfo, ref NativeMethods.SP_DEVINFO_DATA devData, NativeMethods.DEVPROPKEY key, out Guid value)
        {
            value = Guid.Empty;
            uint propType;
            byte[] data = GetRawProperty(hDevInfo, ref devData, key, out propType);
            if (data == null || data.Length != 16) return false;
            value = new Guid(data);
            return true;
        }

        private static bool TryGetBoolProperty(IntPtr hDevInfo, ref NativeMethods.SP_DEVINFO_DATA devData, NativeMethods.DEVPROPKEY key, out bool found)
        {
            found = false;
            uint propType;
            byte[] data = GetRawProperty(hDevInfo, ref devData, key, out propType);
            if (data == null || data.Length < 1) return false;
            found = true;
            return data[0] != 0;
        }

        private static bool TryGetUInt32Property(IntPtr hDevInfo, ref NativeMethods.SP_DEVINFO_DATA devData, NativeMethods.DEVPROPKEY key, out uint value)
        {
            value = 0;
            uint propType;
            byte[] data = GetRawProperty(hDevInfo, ref devData, key, out propType);
            if (data == null || data.Length < 4) return false;
            value = BitConverter.ToUInt32(data, 0);
            return true;
        }

        private static bool TryGetBatteryProperty(IntPtr hDevInfo, ref NativeMethods.SP_DEVINFO_DATA devData, out int percent)
        {
            percent = -1;
            uint propType;
            byte[] data = GetRawProperty(hDevInfo, ref devData, NativeMethods.DEVPKEY_Bluetooth_Battery, out propType);
            if (data == null || data.Length < 1) return false;

            int raw;
            if (data.Length == 1)
            {
                raw = data[0];
            }
            else if (data.Length >= 4)
            {
                raw = (int)BitConverter.ToUInt32(data, 0);
            }
            else
            {
                raw = data[0];
            }

            if (raw < 0 || raw > 100) return false;
            percent = raw;
            return true;
        }
    }

    internal static class BluetoothConnectionManager
    {
        // Tier 1: Windows Bluetooth Audio kernel-streaming control (zero admin, same mechanism as Windows Settings)
        private const int DEVICE_STATEMASK_ALL = 0xF;
        private const int eAll = 2;
        private const int CLSCTX_ALL = 0x17;
        private const int KSPROPERTY_ONESHOT_RECONNECT = 0;
        private const int KSPROPERTY_ONESHOT_DISCONNECT = 1;
        private const int KSPROPERTY_TYPE_GET = 1;

        private static readonly Guid KSPROPSETID_BtAudio = new Guid("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");
        private static readonly PROPERTYKEY PKEY_Device_ContainerId =
            new PROPERTYKEY(new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2);
        private static readonly PROPERTYKEY PKEY_DeviceInterface_FriendlyName =
            new PROPERTYKEY(new Guid("026e516e-b814-414b-83cd-856d6fef4822"), 2);

        // Tier 2: Classic Bluetooth Win32 service control (bthprops.cpl)
        private const uint BLUETOOTH_SERVICE_DISABLE = 0x00000000;
        private const uint BLUETOOTH_SERVICE_ENABLE = 0x00000001;

        private static readonly object _serviceLock = new object();
        private static readonly Dictionary<Guid, Guid[]> _disabledServicesByContainer = new Dictionary<Guid, Guid[]>();

        public sealed class ToggleResult
        {
            public bool Success;
            public string Message;
        }

        public static ToggleResult ToggleDevice(BluetoothDeviceInfo device, bool connect)
        {
            return ToggleDevice(device, connect, true);
        }

        public static ToggleResult ToggleDevice(BluetoothDeviceInfo device, bool connect, bool allowElevation)
        {
            ToggleResult result = new ToggleResult();
            if (device == null)
            {
                result.Success = false;
                result.Message = "Device not found.";
                return result;
            }

            if (connect)
            {
                // If previously disabled via PnP (BLE keyboard/mouse), re-enable PnP root node first
                if (allowElevation && device.IsPnpDisabled && device.RootInstanceIds != null && device.RootInstanceIds.Count > 0)
                {
                    if (SetPnpDeviceEnabled(device.RootInstanceIds, true))
                    {
                        result.Success = true;
                        result.Message = "Reconnecting " + device.Name + "...";
                        return result;
                    }
                }

                // If Classic services were previously disabled by us, re-enable them
                Guid[] savedServices = null;
                lock (_serviceLock)
                {
                    _disabledServicesByContainer.TryGetValue(device.ContainerId, out savedServices);
                }
                if (savedServices != null && savedServices.Length > 0 && device.BluetoothAddress != 0)
                {
                    if (SetClassicServicesState(device.ContainerId, device.BluetoothAddress, true, savedServices))
                    {
                        result.Success = true;
                        result.Message = "Reconnecting " + device.Name + "...";
                        return result;
                    }
                }

                // Tier 1: Bluetooth Audio one-shot reconnect (earbuds / headphones / speakers - no admin required)
                if (SendAudioOneShot(device.ContainerId, device.Name, KSPROPERTY_ONESHOT_RECONNECT))
                {
                    result.Success = true;
                    result.Message = "Connecting " + device.Name + "...";
                    return result;
                }

                // Tier 2: Classic Bluetooth service cycle (off-then-on triggers immediate Windows reconnect)
                if (device.BluetoothAddress != 0 && SetClassicServicesState(device.ContainerId, device.BluetoothAddress, true, null))
                {
                    result.Success = true;
                    result.Message = "Connecting " + device.Name + "...";
                    return result;
                }

                // Tier 3: PnP enable fallback for BLE peripherals (keyboards / mice)
                if (allowElevation && device.RootInstanceIds != null && device.RootInstanceIds.Count > 0)
                {
                    if (SetPnpDeviceEnabled(device.RootInstanceIds, true))
                    {
                        result.Success = true;
                        result.Message = "Enabled " + device.Name + ".";
                        return result;
                    }
                }

                result.Success = false;
                result.Message = "Could not reconnect " + device.Name + ". Make sure it is powered on.";
                return result;
            }
            else
            {
                // Tier 1: Bluetooth Audio one-shot disconnect (cleanest for earbuds/headphones - keeps drivers intact)
                if (SendAudioOneShot(device.ContainerId, device.Name, KSPROPERTY_ONESHOT_DISCONNECT))
                {
                    result.Success = true;
                    result.Message = "Disconnected " + device.Name + ".";
                    return result;
                }

                // Tier 2: Classic Bluetooth service disable (Classic keyboards / mice / controllers)
                if (device.BluetoothAddress != 0 && SetClassicServicesState(device.ContainerId, device.BluetoothAddress, false, null))
                {
                    result.Success = true;
                    result.Message = "Disconnected " + device.Name + ".";
                    return result;
                }

                // Tier 3: BLE keyboard / mouse PnP disable (prompts UAC once if needed, cleanly disconnects BLE)
                if (allowElevation && device.RootInstanceIds != null && device.RootInstanceIds.Count > 0)
                {
                    if (SetPnpDeviceEnabled(device.RootInstanceIds, false))
                    {
                        result.Success = true;
                        result.Message = "Disconnected " + device.Name + ".";
                        return result;
                    }
                }

                result.Success = false;
                result.Message = "Could not disconnect " + device.Name + ".";
                return result;
            }
        }

        private const int DEVICE_STATE_ACTIVE = 0x1;
        private const int eRender = 0;
        private const int eCapture = 1;

        public static bool HasActiveAudio(Guid containerId, string deviceName)
        {
            if (HasPeakAbove(containerId, deviceName, eRender, 0.0005f)) return true;
            if (HasPeakAbove(containerId, deviceName, eCapture, 0.01f)) return true;
            return false;
        }

        private static bool HasPeakAbove(Guid containerId, string deviceName, int dataFlow, float threshold)
        {
            List<IMMDevice> endpoints = FindAudioEndpoints(containerId, deviceName, dataFlow, DEVICE_STATE_ACTIVE);
            bool active = false;
            for (int i = 0; i < endpoints.Count; i++)
            {
                IMMDevice ep = endpoints[i];
                try
                {
                    if (!active)
                    {
                        Guid meterIid = typeof(IAudioMeterInformation).GUID;
                        object meterObj;
                        ep.Activate(ref meterIid, CLSCTX_ALL, IntPtr.Zero, out meterObj);
                        IAudioMeterInformation meter = meterObj as IAudioMeterInformation;
                        if (meter != null)
                        {
                            try
                            {
                                float peak;
                                if (meter.GetPeakValue(out peak) >= 0 && peak > threshold)
                                {
                                    active = true;
                                }
                            }
                            finally
                            {
                                Marshal.ReleaseComObject(meter);
                            }
                        }
                    }
                }
                catch
                {
                }
                finally
                {
                    Marshal.ReleaseComObject(ep);
                }
            }
            return active;
        }

        private static bool SendAudioOneShot(Guid containerId, string deviceName, int ksPropertyId)
        {
            bool accepted = false;
            List<IMMDevice> endpoints = FindAudioEndpoints(containerId, deviceName, eAll, DEVICE_STATEMASK_ALL);
            for (int i = 0; i < endpoints.Count; i++)
            {
                IMMDevice endpoint = endpoints[i];
                try
                {
                    IKsControl control = GetKsControl(endpoint);
                    if (control == null) continue;
                    try
                    {
                        KSPROPERTY prop = new KSPROPERTY();
                        prop.Set = KSPROPSETID_BtAudio;
                        prop.Id = ksPropertyId;
                        prop.Flags = KSPROPERTY_TYPE_GET;
                        int bytesReturned;
                        int hr = control.KsProperty(ref prop, Marshal.SizeOf(typeof(KSPROPERTY)), IntPtr.Zero, 0, out bytesReturned);
                        if (hr >= 0)
                        {
                            accepted = true;
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(control);
                    }
                }
                catch
                {
                    // Endpoint may not support KSPROPSETID_BtAudio; continue checking siblings
                }
                finally
                {
                    Marshal.ReleaseComObject(endpoint);
                }
            }
            return accepted;
        }

        private static List<IMMDevice> FindAudioEndpoints(Guid containerId, string deviceName, int dataFlow, int stateMask)
        {
            List<IMMDevice> matches = new List<IMMDevice>();
            IMMDeviceEnumerator enumerator = null;
            IMMDeviceCollection collection = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                if (enumerator.EnumAudioEndpoints(dataFlow, stateMask, out collection) < 0 || collection == null)
                {
                    return matches;
                }
                int count;
                if (collection.GetCount(out count) < 0) return matches;

                for (int i = 0; i < count; i++)
                {
                    IMMDevice dev;
                    if (collection.Item(i, out dev) < 0 || dev == null) continue;
                    if (EndpointMatches(dev, containerId, deviceName))
                    {
                        matches.Add(dev);
                    }
                    else
                    {
                        Marshal.ReleaseComObject(dev);
                    }
                }
            }
            catch
            {
            }
            finally
            {
                if (collection != null) Marshal.ReleaseComObject(collection);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
            return matches;
        }

        private static bool EndpointMatches(IMMDevice device, Guid containerId, string deviceName)
        {
            IPropertyStore store;
            if (device.OpenPropertyStore(0, out store) < 0 || store == null) return false;
            try
            {
                if (containerId != Guid.Empty)
                {
                    Guid epContainer;
                    if (TryReadStoreGuid(store, PKEY_Device_ContainerId, out epContainer))
                    {
                        return epContainer == containerId;
                    }
                }
                if (!string.IsNullOrEmpty(deviceName))
                {
                    string friendly = ReadStoreString(store, PKEY_DeviceInterface_FriendlyName);
                    if (!string.IsNullOrEmpty(friendly) &&
                        friendly.IndexOf(deviceName, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
                return false;
            }
            finally
            {
                Marshal.ReleaseComObject(store);
            }
        }

        private static bool TryReadStoreGuid(IPropertyStore store, PROPERTYKEY key, out Guid value)
        {
            value = Guid.Empty;
            PROPVARIANT pv = new PROPVARIANT();
            try
            {
                const ushort VT_CLSID = 72;
                if (store.GetValue(ref key, out pv) < 0 || pv.vt != VT_CLSID || pv.pointer == IntPtr.Zero)
                {
                    return false;
                }
                value = (Guid)Marshal.PtrToStructure(pv.pointer, typeof(Guid));
                return true;
            }
            finally
            {
                PropVariantClear(ref pv);
            }
        }

        private static string ReadStoreString(IPropertyStore store, PROPERTYKEY key)
        {
            PROPVARIANT pv = new PROPVARIANT();
            try
            {
                const ushort VT_LPWSTR = 31;
                if (store.GetValue(ref key, out pv) < 0 || pv.vt != VT_LPWSTR || pv.pointer == IntPtr.Zero)
                {
                    return null;
                }
                return Marshal.PtrToStringUni(pv.pointer);
            }
            finally
            {
                PropVariantClear(ref pv);
            }
        }

        private static IKsControl GetKsControl(IMMDevice endpoint)
        {
            IMMDeviceEnumerator enumerator = null;
            IDeviceTopology topology = null;
            IConnector connector = null;
            IMMDevice filter = null;
            try
            {
                Guid topoIid = typeof(IDeviceTopology).GUID;
                object topoObj;
                endpoint.Activate(ref topoIid, CLSCTX_ALL, IntPtr.Zero, out topoObj);
                topology = topoObj as IDeviceTopology;
                if (topology == null) return null;

                topology.GetConnector(0, out connector);
                if (connector == null) return null;

                string filterId;
                connector.GetDeviceIdConnectedTo(out filterId);
                if (string.IsNullOrEmpty(filterId)) return null;

                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                if (enumerator.GetDevice(filterId, out filter) < 0 || filter == null) return null;

                Guid ksIid = typeof(IKsControl).GUID;
                object ksObj;
                filter.Activate(ref ksIid, CLSCTX_ALL, IntPtr.Zero, out ksObj);
                return ksObj as IKsControl;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (filter != null) Marshal.ReleaseComObject(filter);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
                if (connector != null) Marshal.ReleaseComObject(connector);
                if (topology != null) Marshal.ReleaseComObject(topology);
            }
        }

        private static bool SetClassicServicesState(Guid containerId, ulong address, bool enable, Guid[] overrideServices)
        {
            IntPtr hRadio = IntPtr.Zero;
            IntPtr hFind = IntPtr.Zero;
            try
            {
                BLUETOOTH_FIND_RADIO_PARAMS radioParams = new BLUETOOTH_FIND_RADIO_PARAMS();
                radioParams.dwSize = (uint)Marshal.SizeOf(typeof(BLUETOOTH_FIND_RADIO_PARAMS));
                hFind = BluetoothFindFirstRadio(ref radioParams, out hRadio);
                if (hFind == IntPtr.Zero || hRadio == IntPtr.Zero) return false;

                BLUETOOTH_DEVICE_INFO_NATIVE devInfo = new BLUETOOTH_DEVICE_INFO_NATIVE();
                devInfo.dwSize = (uint)Marshal.SizeOf(typeof(BLUETOOTH_DEVICE_INFO_NATIVE));
                devInfo.Address = address;

                if (BluetoothGetDeviceInfo(hRadio, ref devInfo) != 0)
                {
                    return false;
                }

                Guid[] services = overrideServices;
                if (services == null || services.Length == 0)
                {
                    uint count = 32;
                    Guid[] buf = new Guid[count];
                    uint enumRes = BluetoothEnumerateInstalledServices(hRadio, ref devInfo, ref count, buf);
                    if (enumRes != 0 || count == 0)
                    {
                        return false;
                    }
                    services = new Guid[count];
                    Array.Copy(buf, services, (int)count);
                }

                bool anySuccess = false;
                for (int i = 0; i < services.Length; i++)
                {
                    Guid svc = services[i];
                    if (enable)
                    {
                        // Off-then-on ensures Windows re-initiates the connection cleanly
                        BluetoothSetServiceState(hRadio, ref devInfo, ref svc, BLUETOOTH_SERVICE_DISABLE);
                        uint r = BluetoothSetServiceState(hRadio, ref devInfo, ref svc, BLUETOOTH_SERVICE_ENABLE);
                        if (r == 0) anySuccess = true;
                    }
                    else
                    {
                        uint r = BluetoothSetServiceState(hRadio, ref devInfo, ref svc, BLUETOOTH_SERVICE_DISABLE);
                        if (r == 0) anySuccess = true;
                    }
                }

                if (anySuccess)
                {
                    lock (_serviceLock)
                    {
                        if (enable)
                        {
                            _disabledServicesByContainer.Remove(containerId);
                        }
                        else
                        {
                            _disabledServicesByContainer[containerId] = services;
                        }
                    }
                }

                return anySuccess;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (hFind != IntPtr.Zero) BluetoothFindRadioClose(hFind);
                if (hRadio != IntPtr.Zero) CloseHandle(hRadio);
            }
        }

        private static bool SetPnpDeviceEnabled(List<string> instanceIds, bool enable)
        {
            if (instanceIds == null || instanceIds.Count == 0) return false;

            try
            {
                string verbCmd = enable ? "Enable-PnpDevice" : "Disable-PnpDevice";
                StringBuilder script = new StringBuilder();
                script.Append("$ErrorActionPreference='SilentlyContinue'; ");
                for (int i = 0; i < instanceIds.Count; i++)
                {
                    string safeId = instanceIds[i].Replace("'", "''");
                    script.Append(verbCmd);
                    script.Append(" -InstanceId '");
                    script.Append(safeId);
                    script.Append("' -Confirm:$false; ");
                }

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -Command \"" +
                    script.ToString().Replace("\"", "\\\"") + "\"";
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.WindowStyle = ProcessWindowStyle.Hidden;

                using (Process p = Process.Start(psi))
                {
                    if (p == null) return false;
                    p.WaitForExit(15000);
                    return p.ExitCode == 0;
                }
            }
            catch
            {
                // User cancelled UAC or PowerShell failed
                return false;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY
        {
            public Guid fmtid;
            public int pid;

            public PROPERTYKEY(Guid fmt, int id)
            {
                fmtid = fmt;
                pid = id;
            }
        }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct PROPVARIANT
        {
            [FieldOffset(0)] public ushort vt;
            [FieldOffset(8)] public IntPtr pointer;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KSPROPERTY
        {
            public Guid Set;
            public int Id;
            public int Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SYSTEMTIME
        {
            public ushort wYear;
            public ushort wMonth;
            public ushort wDayOfWeek;
            public ushort wDay;
            public ushort wHour;
            public ushort wMinute;
            public ushort wSecond;
            public ushort wMilliseconds;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BLUETOOTH_FIND_RADIO_PARAMS
        {
            public uint dwSize;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct BLUETOOTH_DEVICE_INFO_NATIVE
        {
            public uint dwSize;
            public ulong Address;
            public uint ulClassofDevice;
            public int fConnected;
            public int fRemembered;
            public int fAuthenticated;
            public SYSTEMTIME stLastSeen;
            public SYSTEMTIME stLastUsed;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
            public string szName;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT value);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("bthprops.cpl", SetLastError = true)]
        private static extern IntPtr BluetoothFindFirstRadio(ref BLUETOOTH_FIND_RADIO_PARAMS pbtfrp, out IntPtr phRadio);

        [DllImport("bthprops.cpl", SetLastError = true)]
        private static extern bool BluetoothFindRadioClose(IntPtr hFind);

        [DllImport("bthprops.cpl", SetLastError = true)]
        private static extern uint BluetoothGetDeviceInfo(IntPtr hRadio, ref BLUETOOTH_DEVICE_INFO_NATIVE pbtdi);

        [DllImport("bthprops.cpl", SetLastError = true)]
        private static extern uint BluetoothEnumerateInstalledServices(
            IntPtr hRadio,
            ref BLUETOOTH_DEVICE_INFO_NATIVE pbtdi,
            ref uint pcServiceInout,
            [Out] Guid[] pGuidServices);

        [DllImport("bthprops.cpl", ExactSpelling = true, SetLastError = true)]
        private static extern uint BluetoothSetServiceState(
            IntPtr hRadio,
            ref BLUETOOTH_DEVICE_INFO_NATIVE pbtdi,
            ref Guid pGuidService,
            uint dwServiceFlags);

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator
        {
        }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            void Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object result);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        }

        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetAt(int index, out PROPERTYKEY key);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        }

        [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDeviceTopology
        {
            void GetConnectorCount(out int count);
            void GetConnector(int index, out IConnector connector);
        }

        [ComImport, Guid("9c2c4058-23f5-41de-877a-df3af236a09e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IConnector
        {
            void GetConnectorType(out int type);
            void GetDataFlow(out int flow);
            void ConnectTo(IConnector other);
            void Disconnect();
            void IsConnected(out int connected);
            void GetConnectedTo(out IConnector other);
            void GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
            void GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IKsControl
        {
            [PreserveSig] int KsProperty(ref KSPROPERTY property, int propertyLength, IntPtr data, int dataLength, out int bytesReturned);
        }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioMeterInformation
        {
            [PreserveSig] int GetPeakValue(out float pfPeak);
        }
    }

    internal static class Palette
    {
        public static Color GetBatteryColor(int percent, bool isConnected)
        {
            if (!isConnected) return Color.FromArgb(130, 140, 155);
            if (percent <= 20) return Color.FromArgb(239, 68, 68);   // Red
            if (percent <= 40) return Color.FromArgb(245, 158, 11);  // Amber
            return Color.FromArgb(34, 197, 94);                      // Emerald Green
        }
    }

    internal static class DeviceIconPainter
    {
        public static void DrawDeviceIcon(Graphics g, DeviceCategory category, RectangleF rect, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = rect.X + rect.Width / 2f;
            float cy = rect.Y + rect.Height / 2f;
            float s = Math.Min(rect.Width, rect.Height);

            using (Pen pen = new Pen(color, Math.Max(1.5f, s * 0.085f)))
            using (SolidBrush brush = new SolidBrush(color))
            {
                pen.LineJoin = LineJoin.Round;
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;

                switch (category)
                {
                    case DeviceCategory.Keyboard:
                        DrawKeyboard(g, pen, brush, cx, cy, s);
                        break;
                    case DeviceCategory.Mouse:
                        DrawMouse(g, pen, brush, cx, cy, s);
                        break;
                    case DeviceCategory.Earbuds:
                        DrawEarbuds(g, pen, brush, cx, cy, s);
                        break;
                    case DeviceCategory.Headphones:
                        DrawHeadphones(g, pen, brush, cx, cy, s);
                        break;
                    case DeviceCategory.Gamepad:
                        DrawGamepad(g, pen, brush, cx, cy, s);
                        break;
                    default:
                        DrawBluetoothRune(g, pen, cx, cy, s);
                        break;
                }
            }
        }

        private static void DrawKeyboard(Graphics g, Pen pen, Brush brush, float cx, float cy, float s)
        {
            float w = s * 0.84f;
            float h = s * 0.54f;
            RectangleF body = new RectangleF(cx - w / 2f, cy - h / 2f, w, h);
            using (GraphicsPath path = CreateRoundedRect(body, s * 0.10f))
            {
                g.DrawPath(pen, path);
            }

            // Key dots (top row)
            float keySize = s * 0.08f;
            float topY = body.Top + h * 0.28f;
            for (int i = 0; i < 4; i++)
            {
                float kx = body.Left + w * (0.18f + i * 0.21f) - keySize / 2f;
                g.FillRectangle(brush, kx, topY - keySize / 2f, keySize, keySize);
            }
            // Spacebar row
            float sbW = w * 0.46f;
            float sbH = Math.Max(1.8f, s * 0.075f);
            g.FillRectangle(brush, cx - sbW / 2f, body.Bottom - h * 0.30f, sbW, sbH);
        }

        private static void DrawMouse(Graphics g, Pen pen, Brush brush, float cx, float cy, float s)
        {
            float w = s * 0.54f;
            float h = s * 0.78f;
            RectangleF body = new RectangleF(cx - w / 2f, cy - h / 2f, w, h);
            using (GraphicsPath path = CreateRoundedRect(body, w * 0.48f))
            {
                g.DrawPath(pen, path);
            }
            // Center vertical divider + scroll wheel
            g.DrawLine(pen, cx, body.Top + s * 0.02f, cx, body.Top + h * 0.40f);
            float wheelW = Math.Max(2.2f, s * 0.09f);
            float wheelH = s * 0.16f;
            g.FillRectangle(brush, cx - wheelW / 2f, body.Top + h * 0.17f, wheelW, wheelH);
        }

        private static void DrawEarbuds(Graphics g, Pen pen, Brush brush, float cx, float cy, float s)
        {
            // Left earbud
            float headR = s * 0.16f;
            float lx = cx - s * 0.20f;
            float ly = cy - s * 0.10f;
            g.DrawEllipse(pen, lx - headR, ly - headR, headR * 2f, headR * 2f);
            g.DrawLine(pen, lx + headR * 0.35f, ly + headR * 0.8f, lx + headR * 0.55f, cy + s * 0.34f);

            // Right earbud
            float rx = cx + s * 0.20f;
            float ry = cy - s * 0.10f;
            g.DrawEllipse(pen, rx - headR, ry - headR, headR * 2f, headR * 2f);
            g.DrawLine(pen, rx - headR * 0.35f, ry + headR * 0.8f, rx - headR * 0.55f, cy + s * 0.34f);

            // Inner acoustic dots
            float dot = Math.Max(2f, s * 0.09f);
            g.FillEllipse(brush, lx - dot / 2f, ly - dot / 2f, dot, dot);
            g.FillEllipse(brush, rx - dot / 2f, ry - dot / 2f, dot, dot);
        }

        private static void DrawHeadphones(Graphics g, Pen pen, Brush brush, float cx, float cy, float s)
        {
            float r = s * 0.34f;
            g.DrawArc(pen, cx - r, cy - r * 0.9f, r * 2f, r * 1.9f, 180f, 180f);
            float cupW = s * 0.16f;
            float cupH = s * 0.28f;
            using (GraphicsPath leftCup = CreateRoundedRect(new RectangleF(cx - r - cupW * 0.25f, cy - s * 0.02f, cupW, cupH), s * 0.06f))
            using (GraphicsPath rightCup = CreateRoundedRect(new RectangleF(cx + r - cupW * 0.75f, cy - s * 0.02f, cupW, cupH), s * 0.06f))
            {
                g.FillPath(brush, leftCup);
                g.FillPath(brush, rightCup);
            }
        }

        private static void DrawGamepad(Graphics g, Pen pen, Brush brush, float cx, float cy, float s)
        {
            float w = s * 0.82f;
            float h = s * 0.48f;
            RectangleF body = new RectangleF(cx - w / 2f, cy - h / 2f, w, h);
            using (GraphicsPath path = CreateRoundedRect(body, h * 0.46f))
            {
                g.DrawPath(pen, path);
            }
            // D-pad on left
            float dcx = cx - w * 0.22f;
            float arm = s * 0.10f;
            g.DrawLine(pen, dcx - arm, cy, dcx + arm, cy);
            g.DrawLine(pen, dcx, cy - arm, dcx, cy + arm);
            // Buttons on right
            float dot = Math.Max(2.2f, s * 0.09f);
            g.FillEllipse(brush, cx + w * 0.16f, cy - s * 0.08f, dot, dot);
            g.FillEllipse(brush, cx + w * 0.26f, cy + s * 0.01f, dot, dot);
        }

        private static void DrawBluetoothRune(Graphics g, Pen pen, float cx, float cy, float s)
        {
            float h = s * 0.36f;
            float w = s * 0.20f;
            g.DrawLine(pen, cx, cy - h, cx, cy + h);
            g.DrawLine(pen, cx, cy - h, cx + w, cy - h * 0.38f);
            g.DrawLine(pen, cx + w, cy - h * 0.38f, cx - w, cy + h * 0.38f);
            g.DrawLine(pen, cx - w, cy - h * 0.38f, cx + w, cy + h * 0.38f);
            g.DrawLine(pen, cx + w, cy + h * 0.38f, cx, cy + h);
        }

        internal static GraphicsPath CreateRoundedRect(RectangleF bounds, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2f;
            if (d > bounds.Width) d = bounds.Width;
            if (d > bounds.Height) d = bounds.Height;
            if (d <= 0.1f)
            {
                path.AddRectangle(bounds);
                return path;
            }
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal static class TrayIconRenderer
    {
        public static Icon CreateIcon(int? lowestPercent, bool hasLowAlert, bool lightTaskbar, out IntPtr rawHIcon)
        {
            int size = SystemInformation.SmallIconSize.Width;
            if (size < 16) size = 16;
            if (size > 64) size = 64;

            using (Bitmap bmp = RenderBitmap(size, lowestPercent, hasLowAlert, lightTaskbar))
            {
                rawHIcon = bmp.GetHicon();
                return Icon.FromHandle(rawHIcon);
            }
        }

        internal static Bitmap RenderBitmap(int size, int? lowestPercent, bool hasLowAlert, bool lightTaskbar)
        {
            Bitmap bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                float ringWidth = Math.Max(2.0f, size * 0.135f);
                float pad = (ringWidth * 0.55f) + 0.5f;
                RectangleF ringRect = new RectangleF(pad, pad, size - (pad * 2f), size - (pad * 2f));

                Color trackColor = lightTaskbar
                    ? Color.FromArgb(55, 15, 23, 42)
                    : Color.FromArgb(65, 255, 255, 255);

                Color runeColor;
                if (lowestPercent.HasValue)
                {
                    int pct = Math.Max(0, Math.Min(100, lowestPercent.Value));
                    Color ringColor = Palette.GetBatteryColor(pct, true);

                    // Background track ring
                    using (Pen trackPen = new Pen(trackColor, ringWidth))
                    {
                        g.DrawEllipse(trackPen, ringRect);
                    }

                    // Active charge ring (clockwise from 12 o'clock)
                    using (Pen arcPen = new Pen(ringColor, ringWidth))
                    {
                        arcPen.StartCap = LineCap.Round;
                        arcPen.EndCap = LineCap.Round;
                        if (pct >= 99)
                        {
                            g.DrawEllipse(arcPen, ringRect);
                        }
                        else if (pct > 0)
                        {
                            float sweep = Math.Max(20f, (360f * pct) / 100f);
                            g.DrawArc(arcPen, ringRect, -90f, sweep);
                        }
                    }

                    if (hasLowAlert)
                    {
                        runeColor = Color.FromArgb(239, 68, 68);
                    }
                    else
                    {
                        runeColor = lightTaskbar
                            ? Color.FromArgb(15, 23, 42)
                            : Color.FromArgb(248, 250, 252);
                    }
                }
                else
                {
                    // Disconnected / no reporting devices: subtle muted ring + muted Bluetooth rune
                    Color mutedRing = lightTaskbar
                        ? Color.FromArgb(95, 100, 116, 139)
                        : Color.FromArgb(100, 148, 163, 184);
                    using (Pen trackPen = new Pen(mutedRing, Math.Max(1.6f, ringWidth * 0.85f)))
                    {
                        g.DrawEllipse(trackPen, ringRect);
                    }
                    runeColor = lightTaskbar
                        ? Color.FromArgb(100, 116, 139)
                        : Color.FromArgb(148, 163, 184);
                }

                // Crisp centered Bluetooth emblem
                float cx = size * 0.5f;
                float cy = size * 0.5f;
                float runeH = size * 0.255f;
                float runeW = size * 0.165f;
                float runeStroke = Math.Max(1.1f, size * 0.066f);

                using (Pen btPen = new Pen(runeColor, runeStroke))
                {
                    btPen.LineJoin = LineJoin.Miter;
                    btPen.StartCap = LineCap.Round;
                    btPen.EndCap = LineCap.Round;

                    PointF top = new PointF(cx, cy - runeH);
                    PointF bottom = new PointF(cx, cy + runeH);
                    PointF rightUpper = new PointF(cx + runeW, cy - (runeH * 0.45f));
                    PointF rightLower = new PointF(cx + runeW, cy + (runeH * 0.45f));
                    PointF leftUpper = new PointF(cx - (runeW * 0.92f), cy - (runeH * 0.45f));
                    PointF leftLower = new PointF(cx - (runeW * 0.92f), cy + (runeH * 0.45f));

                    // Spine + upper/lower loops + crossing strokes
                    g.DrawLine(btPen, top, bottom);
                    g.DrawLines(btPen, new PointF[] { leftUpper, rightLower, bottom });
                    g.DrawLines(btPen, new PointF[] { leftLower, rightUpper, top });
                }
            }
            return bmp;
        }
    }

    internal sealed class DeviceToggleEventArgs : EventArgs
    {
        public readonly BluetoothDeviceInfo Device;
        public readonly bool Connect;

        public DeviceToggleEventArgs(BluetoothDeviceInfo device, bool connect)
        {
            Device = device;
            Connect = connect;
        }
    }

    internal sealed class BatteryFlyoutForm : Form
    {
        private List<BluetoothDeviceInfo> _devices;
        private AppSettings _settings;
        private DateTime _lastUpdated;
        private Dictionary<Guid, string> _pendingStatus;
        private Dictionary<Guid, int> _idleMinutesByContainer;
        private bool _isLight;
        private float _dpiScale;
        private int _hoveredRowIndex;
        private int _hoveredToggleIndex;
        private bool _hoverMinimize;
        private bool _hoverMenu;
        private Rectangle _minimizeRect;
        private Rectangle _menuRect;
        private List<Rectangle> _rowRects;
        private List<Rectangle> _toggleRects;
        private readonly ToolTip _toolTip;
        private string _activeTooltip;

        public event EventHandler RefreshRequested;
        public event EventHandler<Point> ContextMenuRequested;
        public event EventHandler<DeviceToggleEventArgs> DeviceToggleRequested;

        public DateTime LastDeactivatedUtc { get; private set; }

        public BatteryFlyoutForm()
        {
            _devices = new List<BluetoothDeviceInfo>();
            _settings = new AppSettings();
            _pendingStatus = new Dictionary<Guid, string>();
            _idleMinutesByContainer = new Dictionary<Guid, int>();
            _rowRects = new List<Rectangle>();
            _toggleRects = new List<Rectangle>();
            _hoveredRowIndex = -1;
            _hoveredToggleIndex = -1;
            _dpiScale = 1.0f;
            _activeTooltip = string.Empty;
            _toolTip = new ToolTip();
            _toolTip.InitialDelay = 250;
            _toolTip.ReshowDelay = 100;
            LastDeactivatedUtc = DateTime.MinValue;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = true;
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

            RefreshDpiScale();
            Width = S(392);
            Height = S(200);

            Deactivate += OnFormDeactivate;
            KeyDown += OnFormKeyDown;
            MouseMove += OnFormMouseMove;
            MouseLeave += OnFormMouseLeave;
            MouseClick += OnFormMouseClick;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _toolTip.Dispose();
            }
            base.Dispose(disposing);
        }

        private void RefreshDpiScale()
        {
            try
            {
                using (Graphics g = CreateGraphics())
                {
                    if (g.DpiX > 0f)
                    {
                        _dpiScale = g.DpiX / 96f;
                    }
                }
            }
            catch
            {
                _dpiScale = 1.0f;
            }
            if (_dpiScale < 1.0f) _dpiScale = 1.0f;
        }

        private int S(int logicalPx)
        {
            return (int)Math.Round(logicalPx * _dpiScale);
        }

        private float Sf(float logicalPx)
        {
            return logicalPx * _dpiScale;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                cp.ExStyle |= 0x00000080;    // WS_EX_TOOLWINDOW (hide from Alt+Tab)
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            RefreshDpiScale();
            ApplyDwmAttributes();
        }

        private void ApplyDwmAttributes()
        {
            try
            {
                int cornerPref = NativeMethods.DWMWCP_ROUND;
                NativeMethods.DwmSetWindowAttribute(
                    Handle,
                    NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE,
                    ref cornerPref,
                    sizeof(int));

                int darkMode = _isLight ? 0 : 1;
                NativeMethods.DwmSetWindowAttribute(
                    Handle,
                    NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE,
                    ref darkMode,
                    sizeof(int));
            }
            catch
            {
                // Older Windows 10 builds ignore these attributes gracefully
            }
        }

        public void UpdateData(
            List<BluetoothDeviceInfo> devices,
            AppSettings settings,
            DateTime lastUpdated,
            Dictionary<Guid, string> pendingStatus,
            Dictionary<Guid, bool> pinnedVisible,
            Dictionary<Guid, int> idleMinutes)
        {
            _isLight = ThemeHelper.IsAppsLightTheme();
            _settings = settings;
            _lastUpdated = lastUpdated;
            _pendingStatus = pendingStatus != null
                ? new Dictionary<Guid, string>(pendingStatus)
                : new Dictionary<Guid, string>();
            _idleMinutesByContainer = idleMinutes != null
                ? new Dictionary<Guid, int>(idleMinutes)
                : new Dictionary<Guid, int>();

            List<BluetoothDeviceInfo> visible = new List<BluetoothDeviceInfo>();
            for (int i = 0; i < devices.Count; i++)
            {
                BluetoothDeviceInfo d = devices[i];
                bool isPinned = pinnedVisible != null && pinnedVisible.ContainsKey(d.ContainerId);
                bool isBusy = _pendingStatus.ContainsKey(d.ContainerId);
                if (d.IsConnected || settings.ShowDisconnected || isPinned || isBusy)
                {
                    visible.Add(d);
                }
            }
            _devices = visible;

            RecalculateSizeAndPosition();
            if (IsHandleCreated)
            {
                ApplyDwmAttributes();
            }
            Invalidate();
        }

        public void ShowNearTray()
        {
            RefreshDpiScale();
            RecalculateSizeAndPosition();
            Show();
            Activate();
            BringToFront();
        }

        private void RecalculateSizeAndPosition()
        {
            int headerH = S(54);
            int footerH = S(38);
            int padY = S(10);
            int rowH = S(68);
            int rowGap = S(8);

            Rectangle workArea = Screen.PrimaryScreen.WorkingArea;
            int maxRows = Math.Max(4, Math.Min(8, (workArea.Height - S(160)) / (rowH + rowGap)));

            int bodyH;
            if (_devices.Count == 0)
            {
                bodyH = S(112);
            }
            else
            {
                int displayCount = Math.Min(_devices.Count, maxRows);
                bodyH = (displayCount * rowH) + ((displayCount - 1) * rowGap) + (padY * 2);
            }

            Width = S(392);
            Height = headerH + bodyH + footerH;

            int margin = S(12);
            int x = workArea.Right - Width - margin;
            int y = workArea.Bottom - Height - margin;

            // Clamp safely within working area
            if (x < workArea.Left + margin) x = workArea.Left + margin;
            if (y < workArea.Top + margin) y = workArea.Top + margin;

            Location = new Point(x, y);
        }

        private void OnFormDeactivate(object sender, EventArgs e)
        {
            LastDeactivatedUtc = DateTime.UtcNow;
            Hide();
        }

        private void OnFormKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                Hide();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.F5)
            {
                if (RefreshRequested != null) RefreshRequested(this, EventArgs.Empty);
                e.Handled = true;
            }
        }

        private void OnFormMouseMove(object sender, MouseEventArgs e)
        {
            bool changed = false;
            bool hmin = _minimizeRect.Contains(e.Location);
            bool hm = _menuRect.Contains(e.Location);

            if (hmin != _hoverMinimize || hm != _hoverMenu)
            {
                _hoverMinimize = hmin;
                _hoverMenu = hm;
                changed = true;
            }

            int rowHover = -1;
            for (int i = 0; i < _rowRects.Count; i++)
            {
                if (_rowRects[i].Contains(e.Location))
                {
                    rowHover = i;
                    break;
                }
            }
            if (rowHover != _hoveredRowIndex)
            {
                _hoveredRowIndex = rowHover;
                changed = true;
            }

            int toggleHover = -1;
            for (int i = 0; i < _toggleRects.Count; i++)
            {
                Rectangle hit = Rectangle.Inflate(_toggleRects[i], S(4), S(4));
                if (hit.Contains(e.Location))
                {
                    toggleHover = i;
                    break;
                }
            }
            if (toggleHover != _hoveredToggleIndex)
            {
                _hoveredToggleIndex = toggleHover;
                changed = true;
            }

            string desiredTip = string.Empty;
            if (hmin)
            {
                desiredTip = "Minimize to tray";
            }
            else if (toggleHover >= 0 && toggleHover < _devices.Count)
            {
                BluetoothDeviceInfo d = _devices[toggleHover];
                string busyText;
                if (_pendingStatus.TryGetValue(d.ContainerId, out busyText))
                {
                    desiredTip = busyText;
                }
                else
                {
                    desiredTip = d.IsConnected
                        ? ("Disconnect " + d.Name)
                        : ("Connect " + d.Name);
                }
            }

            if (desiredTip != _activeTooltip)
            {
                _activeTooltip = desiredTip;
                _toolTip.SetToolTip(this, desiredTip);
            }

            Cursor = (hmin || hm || toggleHover >= 0) ? Cursors.Hand : Cursors.Default;
            if (changed) Invalidate();
        }

        private void OnFormMouseLeave(object sender, EventArgs e)
        {
            _hoverMinimize = false;
            _hoverMenu = false;
            _hoveredRowIndex = -1;
            _hoveredToggleIndex = -1;
            if (_activeTooltip.Length > 0)
            {
                _activeTooltip = string.Empty;
                _toolTip.SetToolTip(this, string.Empty);
            }
            Cursor = Cursors.Default;
            Invalidate();
        }

        private void OnFormMouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;

            if (_minimizeRect.Contains(e.Location))
            {
                LastDeactivatedUtc = DateTime.UtcNow;
                Hide();
                return;
            }

            if (_menuRect.Contains(e.Location))
            {
                if (ContextMenuRequested != null)
                {
                    ContextMenuRequested(this, PointToScreen(new Point(_menuRect.Left, _menuRect.Top)));
                }
                return;
            }

            for (int i = 0; i < _toggleRects.Count && i < _devices.Count; i++)
            {
                Rectangle hit = Rectangle.Inflate(_toggleRects[i], S(4), S(4));
                if (hit.Contains(e.Location))
                {
                    BluetoothDeviceInfo dev = _devices[i];
                    if (_pendingStatus.ContainsKey(dev.ContainerId))
                    {
                        return;
                    }
                    if (DeviceToggleRequested != null)
                    {
                        DeviceToggleRequested(this, new DeviceToggleEventArgs(dev, !dev.IsConnected));
                    }
                    return;
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color bg = _isLight ? Color.FromArgb(248, 250, 252) : Color.FromArgb(28, 32, 40);
            Color cardBg = _isLight ? Color.FromArgb(255, 255, 255) : Color.FromArgb(38, 43, 54);
            Color cardHoverBg = _isLight ? Color.FromArgb(241, 245, 249) : Color.FromArgb(46, 52, 65);
            Color border = _isLight ? Color.FromArgb(218, 224, 232) : Color.FromArgb(56, 63, 78);
            Color divider = _isLight ? Color.FromArgb(229, 233, 240) : Color.FromArgb(48, 54, 67);
            Color primaryText = _isLight ? Color.FromArgb(15, 23, 42) : Color.FromArgb(243, 244, 246);
            Color secondaryText = _isLight ? Color.FromArgb(100, 116, 139) : Color.FromArgb(156, 163, 175);
            Color trackBg = _isLight ? Color.FromArgb(226, 232, 240) : Color.FromArgb(58, 65, 80);
            Color btnHover = _isLight ? Color.FromArgb(226, 232, 240) : Color.FromArgb(55, 62, 77);

            using (SolidBrush bgBrush = new SolidBrush(bg))
            {
                g.FillRectangle(bgBrush, ClientRectangle);
            }

            // Crisp outer border
            using (Pen borderPen = new Pen(border, 1f))
            {
                g.DrawRectangle(borderPen, 0, 0, Width - 1, Height - 1);
            }

            // Header section
            int headerH = S(54);
            int connectedCount = 0;
            for (int i = 0; i < _devices.Count; i++)
            {
                if (_devices[i].IsConnected) connectedCount++;
            }

            using (Font titleFont = new Font("Segoe UI Semibold", Sf(14.5f), FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font subFont = new Font("Segoe UI", Sf(11.0f), FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush pBrush = new SolidBrush(primaryText))
            using (SolidBrush sBrush = new SolidBrush(secondaryText))
            {
                g.DrawString("Bluetooth Batteries", titleFont, pBrush, Sf(16f), Sf(10f));
                string subText = connectedCount == 1
                    ? "1 device connected"
                    : string.Format(CultureInfo.InvariantCulture, "{0} devices connected", connectedCount);
                g.DrawString(subText, subFont, sBrush, Sf(16f), Sf(30f));
            }

            // Single clean Windows-native Minimize button
            _minimizeRect = new Rectangle(Width - S(42), S(13), S(28), S(28));
            DrawMinimizeButton(g, _minimizeRect, _hoverMinimize, btnHover, primaryText);

            using (Pen divPen = new Pen(divider, 1f))
            {
                g.DrawLine(divPen, S(12), headerH, Width - S(12), headerH);
            }

            // Body: Device cards or Empty state
            _rowRects.Clear();
            _toggleRects.Clear();
            int y = headerH + S(10);
            int rowH = S(68);
            int rowGap = S(8);

            if (_devices.Count == 0)
            {
                DrawEmptyState(g, new Rectangle(S(16), y, Width - S(32), S(92)), cardBg, border, primaryText, secondaryText);
            }
            else
            {
                int footerTopLimit = Height - S(44);
                for (int i = 0; i < _devices.Count; i++)
                {
                    if (y + rowH > footerTopLimit) break;
                    Rectangle rowRect = new Rectangle(S(14), y, Width - S(28), rowH);
                    _rowRects.Add(rowRect);
                    Rectangle toggleRect = DrawDeviceCard(
                        g,
                        _devices[i],
                        rowRect,
                        i == _hoveredRowIndex ? cardHoverBg : cardBg,
                        border,
                        primaryText,
                        secondaryText,
                        trackBg,
                        i == _hoveredToggleIndex);
                    _toggleRects.Add(toggleRect);
                    y += rowH + rowGap;
                }
            }

            // Footer bar
            int footerTop = Height - S(38);
            using (Pen divPen = new Pen(divider, 1f))
            {
                g.DrawLine(divPen, S(12), footerTop, Width - S(12), footerTop);
            }

            string alertText = _settings.LowBatteryThreshold > 0
                ? string.Format(CultureInfo.InvariantCulture, "Alert <= {0}%", _settings.LowBatteryThreshold)
                : "Alerts off";
            string updatedText = _lastUpdated == DateTime.MinValue
                ? "Scanning..."
                : string.Format(CultureInfo.InvariantCulture, "Updated {0:HH:mm}  \u2022  {1}", _lastUpdated, alertText);

            using (Font footerFont = new Font("Segoe UI", Sf(11.0f), FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush sBrush = new SolidBrush(secondaryText))
            {
                g.DrawString(updatedText, footerFont, sBrush, Sf(16f), footerTop + Sf(11f));
            }

            _menuRect = new Rectangle(Width - S(86), footerTop + S(6), S(72), S(26));
            if (_hoverMenu)
            {
                using (GraphicsPath mp = DeviceIconPainter.CreateRoundedRect(_menuRect, Sf(6f)))
                using (SolidBrush hb = new SolidBrush(btnHover))
                {
                    g.FillPath(hb, mp);
                }
            }
            using (Font menuFont = new Font("Segoe UI Semibold", Sf(11.2f), FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush pBrush = new SolidBrush(primaryText))
            using (StringFormat sf = new StringFormat(StringFormatFlags.NoWrap))
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString("Options \u25BE", menuFont, pBrush, _menuRect, sf);
            }
        }

        private void DrawMinimizeButton(Graphics g, Rectangle rect, bool hovered, Color hoverBg, Color iconColor)
        {
            if (hovered)
            {
                using (GraphicsPath p = DeviceIconPainter.CreateRoundedRect(rect, Sf(6f)))
                using (SolidBrush b = new SolidBrush(hoverBg))
                {
                    g.FillPath(b, p);
                }
            }

            // Crisp native Windows minimize bar (pixel-aligned horizontal dash)
            float cx = rect.X + (rect.Width / 2f);
            float cy = (float)Math.Round(rect.Y + (rect.Height * 0.54f));
            float halfW = Sf(5.5f);
            using (Pen pen = new Pen(iconColor, Math.Max(1.5f, Sf(1.6f))))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, cx - halfW, cy, cx + halfW, cy);
            }
        }

        private Rectangle DrawDeviceCard(
            Graphics g,
            BluetoothDeviceInfo dev,
            Rectangle rect,
            Color surfaceColor,
            Color borderColor,
            Color primaryText,
            Color secondaryText,
            Color trackBg,
            bool toggleHovered)
        {
            Color accent = Palette.GetBatteryColor(dev.BatteryPercent, dev.IsConnected);
            bool isLow = dev.IsConnected && _settings.LowBatteryThreshold > 0 && dev.BatteryPercent <= _settings.LowBatteryThreshold;
            string busyText;
            bool isBusy = _pendingStatus.TryGetValue(dev.ContainerId, out busyText);

            using (GraphicsPath cardPath = DeviceIconPainter.CreateRoundedRect(rect, Sf(9f)))
            using (SolidBrush cardBrush = new SolidBrush(surfaceColor))
            using (Pen cardBorder = new Pen(isLow ? Color.FromArgb(140, 239, 68, 68) : borderColor, 1f))
            {
                g.FillPath(cardBrush, cardPath);
                g.DrawPath(cardBorder, cardPath);
            }

            // Icon circle badge on left
            RectangleF badgeRect = new RectangleF(rect.X + Sf(12f), rect.Y + Sf(14f), Sf(38f), Sf(38f));
            Color badgeFill = Color.FromArgb(_isLight ? 28 : 38, accent.R, accent.G, accent.B);
            using (SolidBrush badgeBrush = new SolidBrush(badgeFill))
            {
                g.FillEllipse(badgeBrush, badgeRect);
            }
            RectangleF iconRect = new RectangleF(badgeRect.X + Sf(8f), badgeRect.Y + Sf(8f), Sf(22f), Sf(22f));
            DeviceIconPainter.DrawDeviceIcon(g, dev.Category, iconRect, accent);

            // Fluent ON/OFF Toggle Switch on the far right
            int toggleW = S(36);
            int toggleH = S(20);
            Rectangle toggleRect = new Rectangle(rect.Right - toggleW - S(12), rect.Y + S(14), toggleW, toggleH);
            DrawToggleSwitch(g, toggleRect, dev.IsConnected, isBusy, toggleHovered);

            // Device Name + Status line + Battery %
            float textLeft = rect.X + Sf(60f);
            float pctWidth = Sf(50f);
            float pctRight = toggleRect.Left - Sf(8f);
            float nameWidth = pctRight - pctWidth - textLeft - Sf(4f);
            if (nameWidth < Sf(60f)) nameWidth = Sf(60f);

            using (Font nameFont = new Font("Segoe UI Semibold", Sf(12.8f), FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font subFont = new Font("Segoe UI", Sf(10.8f), FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font pctFont = new Font("Segoe UI", Sf(15.5f), FontStyle.Bold, GraphicsUnit.Pixel))
            using (SolidBrush nameBrush = new SolidBrush(dev.IsConnected ? primaryText : secondaryText))
            using (SolidBrush subBrush = new SolidBrush(isBusy ? Color.FromArgb(59, 130, 246) : (isLow ? Color.FromArgb(239, 68, 68) : secondaryText)))
            using (SolidBrush pctBrush = new SolidBrush(accent))
            using (StringFormat ellipsis = new StringFormat(StringFormatFlags.NoWrap))
            using (StringFormat rightAlign = new StringFormat(StringFormatFlags.NoWrap))
            {
                ellipsis.Trimming = StringTrimming.EllipsisCharacter;

                rightAlign.Alignment = StringAlignment.Far;
                rightAlign.LineAlignment = StringAlignment.Center;

                g.DrawString(dev.Name, nameFont, nameBrush, new RectangleF(textLeft, rect.Y + Sf(9f), nameWidth, Sf(20f)), ellipsis);

                string statusLine;
                if (isBusy)
                {
                    statusLine = dev.GetCategoryLabel() + "  \u2022  " + busyText;
                }
                else if (!dev.IsConnected)
                {
                    statusLine = dev.GetCategoryLabel() + "  \u2022  Disconnected";
                }
                else if (isLow)
                {
                    statusLine = dev.GetCategoryLabel() + "  \u2022  Low battery \u2014 recharge";
                }
                else
                {
                    int idleMins;
                    if (_settings.AudioIdleDisconnectMinutes > 0
                        && dev.IsAudioDevice()
                        && _idleMinutesByContainer.TryGetValue(dev.ContainerId, out idleMins)
                        && idleMins >= 1)
                    {
                        statusLine = dev.GetCategoryLabel() + string.Format(
                            CultureInfo.InvariantCulture,
                            "  \u2022  Idle {0}m (off at {1}m)",
                            idleMins,
                            _settings.AudioIdleDisconnectMinutes);
                    }
                    else
                    {
                        statusLine = dev.GetCategoryLabel() + "  \u2022  Connected";
                    }
                }
                g.DrawString(statusLine, subFont, subBrush, new RectangleF(textLeft, rect.Y + Sf(29f), nameWidth + pctWidth, Sf(16f)), ellipsis);

                string pctText = dev.BatteryPercent.ToString(CultureInfo.InvariantCulture) + "%";
                g.DrawString(pctText, pctFont, pctBrush, new RectangleF(pctRight - pctWidth, rect.Y + Sf(10f), pctWidth, Sf(26f)), rightAlign);
            }

            // Smooth battery progress bar along bottom of card
            RectangleF barTrack = new RectangleF(textLeft, rect.Y + Sf(51f), rect.Width - Sf(72f), Sf(6f));
            using (GraphicsPath tp = DeviceIconPainter.CreateRoundedRect(barTrack, Sf(3f)))
            using (SolidBrush tb = new SolidBrush(trackBg))
            {
                g.FillPath(tb, tp);
            }

            if (dev.BatteryPercent > 0)
            {
                float fillW = Math.Max(Sf(6f), (barTrack.Width * dev.BatteryPercent) / 100f);
                RectangleF barFill = new RectangleF(barTrack.X, barTrack.Y, fillW, barTrack.Height);
                using (GraphicsPath fp = DeviceIconPainter.CreateRoundedRect(barFill, Sf(3f)))
                using (SolidBrush fb = new SolidBrush(accent))
                {
                    g.FillPath(fb, fp);
                }
            }

            return toggleRect;
        }

        private void DrawToggleSwitch(Graphics g, Rectangle rect, bool isOn, bool isBusy, bool hovered)
        {
            RectangleF pill = new RectangleF(rect.X, rect.Y, rect.Width, rect.Height);
            float radius = rect.Height / 2f;

            Color fillColor;
            Color strokeColor;
            Color thumbColor = Color.White;

            if (isBusy)
            {
                fillColor = _isLight ? Color.FromArgb(147, 197, 253) : Color.FromArgb(59, 100, 165);
                strokeColor = fillColor;
            }
            else if (isOn)
            {
                fillColor = hovered ? Color.FromArgb(59, 130, 246) : Color.FromArgb(37, 99, 235);
                strokeColor = fillColor;
            }
            else
            {
                fillColor = _isLight
                    ? (hovered ? Color.FromArgb(203, 213, 225) : Color.FromArgb(226, 232, 240))
                    : (hovered ? Color.FromArgb(71, 80, 99) : Color.FromArgb(55, 62, 77));
                strokeColor = _isLight
                    ? Color.FromArgb(148, 163, 184)
                    : Color.FromArgb(100, 112, 134);
                thumbColor = _isLight ? Color.FromArgb(71, 85, 105) : Color.FromArgb(203, 213, 225);
            }

            using (GraphicsPath pillPath = DeviceIconPainter.CreateRoundedRect(pill, radius))
            using (SolidBrush fillBrush = new SolidBrush(fillColor))
            using (Pen strokePen = new Pen(strokeColor, 1f))
            {
                g.FillPath(fillBrush, pillPath);
                g.DrawPath(strokePen, pillPath);
            }

            float thumbPad = Sf(3f);
            float thumbD = rect.Height - (thumbPad * 2f);
            float thumbX;
            if (isBusy)
            {
                thumbX = rect.X + (rect.Width - thumbD) / 2f;
            }
            else if (isOn)
            {
                thumbX = rect.Right - thumbPad - thumbD;
            }
            else
            {
                thumbX = rect.X + thumbPad;
            }

            using (SolidBrush thumbBrush = new SolidBrush(thumbColor))
            {
                g.FillEllipse(thumbBrush, thumbX, rect.Y + thumbPad, thumbD, thumbD);
            }
        }

        private void DrawEmptyState(
            Graphics g,
            Rectangle rect,
            Color surface,
            Color border,
            Color primaryText,
            Color secondaryText)
        {
            using (GraphicsPath p = DeviceIconPainter.CreateRoundedRect(rect, Sf(9f)))
            using (SolidBrush b = new SolidBrush(surface))
            using (Pen pen = new Pen(border, 1f))
            {
                g.FillPath(b, p);
                g.DrawPath(pen, p);
            }

            using (Font f1 = new Font("Segoe UI Semibold", Sf(12.6f), FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font f2 = new Font("Segoe UI", Sf(11.0f), FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush b1 = new SolidBrush(primaryText))
            using (SolidBrush b2 = new SolidBrush(secondaryText))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                g.DrawString("No Bluetooth batteries detected", f1, b1, new RectangleF(rect.X + Sf(12f), rect.Y + Sf(16f), rect.Width - Sf(24f), Sf(22f)), sf);
                g.DrawString(
                    "Connect your Bluetooth keyboard, mouse, or earbuds.\nAny device showing battery in Windows Settings appears here.",
                    f2,
                    b2,
                    new RectangleF(rect.X + Sf(14f), rect.Y + Sf(40f), rect.Width - Sf(28f), Sf(44f)),
                    sf);
            }
        }
    }

    internal sealed class HiddenMessageWindow : NativeWindow, IDisposable
    {
        public event EventHandler DeviceChanged;
        public event EventHandler ShowFlyoutSignaled;

        public HiddenMessageWindow()
        {
            CreateParams cp = new CreateParams();
            cp.Caption = "BtBatteryTray_MsgWin";
            CreateHandle(cp);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_DEVICECHANGE)
            {
                int wparam = m.WParam.ToInt32();
                if (wparam == NativeMethods.DBT_DEVNODES_CHANGED)
                {
                    if (DeviceChanged != null) DeviceChanged(this, EventArgs.Empty);
                }
            }
            else if (Program.ShowFlyoutMessage != 0 && (uint)m.Msg == Program.ShowFlyoutMessage)
            {
                if (ShowFlyoutSignaled != null) ShowFlyoutSignaled(this, EventArgs.Empty);
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero)
            {
                DestroyHandle();
            }
        }
    }

    internal sealed class TrayAppContext : ApplicationContext
    {
        private readonly AppSettings _settings;
        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _menu;
        private readonly BatteryFlyoutForm _flyout;
        private readonly HiddenMessageWindow _msgWindow;
        private readonly System.Windows.Forms.Timer _pollTimer;
        private readonly System.Windows.Forms.Timer _debounceTimer;
        private readonly System.Windows.Forms.Timer _updateTimer;
        private readonly System.Windows.Forms.Timer _audioActivityTimer;
        private readonly SynchronizationContext _uiContext;

        private List<BluetoothDeviceInfo> _devices;
        private string _lastDiagnosticReport;
        private DateTime _lastUpdated;
        private IntPtr _currentHIcon;
        private Icon _currentIcon;
        private int _audioCheckInFlight;
        private bool _isDisposed;

        // Per-device alert state: 0 = ok, 1 = warned at threshold, 2 = critical <= 10%
        private readonly Dictionary<Guid, int> _alertState;
        private readonly Dictionary<Guid, string> _pendingToggleStatus;
        private readonly Dictionary<Guid, bool> _pendingToggleTarget;
        private readonly Dictionary<Guid, bool> _pinnedVisibleContainers;
        private readonly Dictionary<Guid, BluetoothDeviceInfo> _cachedToggledDevices;
        private readonly Dictionary<Guid, DateTime> _lastAudioActivityUtc;

        private ToolStripMenuItem _showDisconnectedItem;
        private ToolStripMenuItem _startupItem;
        private ToolStripMenuItem _autoUpdateItem;
        private readonly Dictionary<int, ToolStripMenuItem> _thresholdItems;
        private readonly Dictionary<int, ToolStripMenuItem> _audioIdleItems;
        private readonly Dictionary<int, ToolStripMenuItem> _intervalItems;

        public TrayAppContext(bool showOnStart, bool justUpdated)
        {
            _settings = AppSettings.Load();
            _devices = new List<BluetoothDeviceInfo>();
            _lastDiagnosticReport = string.Empty;
            _lastUpdated = DateTime.MinValue;
            _currentHIcon = IntPtr.Zero;
            _audioCheckInFlight = 0;
            _isDisposed = false;
            _alertState = new Dictionary<Guid, int>();
            _pendingToggleStatus = new Dictionary<Guid, string>();
            _pendingToggleTarget = new Dictionary<Guid, bool>();
            _pinnedVisibleContainers = new Dictionary<Guid, bool>();
            _cachedToggledDevices = new Dictionary<Guid, BluetoothDeviceInfo>();
            _lastAudioActivityUtc = new Dictionary<Guid, DateTime>();
            _thresholdItems = new Dictionary<int, ToolStripMenuItem>();
            _audioIdleItems = new Dictionary<int, ToolStripMenuItem>();
            _intervalItems = new Dictionary<int, ToolStripMenuItem>();

            _menu = BuildContextMenu();

            _notifyIcon = new NotifyIcon();
            _notifyIcon.ContextMenuStrip = _menu;
            _notifyIcon.Visible = true;
            _notifyIcon.Text = "BT Battery Tray";
            _notifyIcon.MouseClick += OnTrayMouseClick;
            _notifyIcon.BalloonTipClicked += OnBalloonClicked;

            _flyout = new BatteryFlyoutForm();
            _flyout.RefreshRequested += delegate { RefreshDevices(false); };
            _flyout.ContextMenuRequested += delegate(object s, Point pt) { _menu.Show(pt); };
            _flyout.DeviceToggleRequested += OnDeviceToggleRequested;

            // Capture WinForms SynchronizationContext after control creation
            _uiContext = SynchronizationContext.Current;

            _msgWindow = new HiddenMessageWindow();
            _msgWindow.DeviceChanged += OnDeviceChanged;
            _msgWindow.ShowFlyoutSignaled += delegate { ShowFlyout(); };

            _pollTimer = new System.Windows.Forms.Timer();
            _pollTimer.Interval = _settings.PollIntervalSeconds * 1000;
            _pollTimer.Tick += delegate { RefreshDevices(false); };
            _pollTimer.Start();

            _debounceTimer = new System.Windows.Forms.Timer();
            _debounceTimer.Interval = 1500;
            _debounceTimer.Tick += delegate
            {
                _debounceTimer.Stop();
                RefreshDevices(false);
            };

            // Audio idle battery-saver monitor: checks active audio/mic every 5 seconds
            _audioActivityTimer = new System.Windows.Forms.Timer();
            _audioActivityTimer.Interval = 5000;
            _audioActivityTimer.Tick += delegate { CheckAudioIdleDevices(); };
            _audioActivityTimer.Start();

            // Auto-update timer: first check 8s after launch, then every 5 minutes
            _updateTimer = new System.Windows.Forms.Timer();
            _updateTimer.Interval = 8000;
            _updateTimer.Tick += delegate
            {
                _updateTimer.Interval = 5 * 60 * 1000;
                if (_settings.AutoUpdateEnabled)
                {
                    TriggerUpdateCheck(false);
                }
            };
            _updateTimer.Start();

            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            // Initial scan immediately
            RefreshDevices(true);

            if (showOnStart)
            {
                ShowFlyout();
            }
            else if (justUpdated)
            {
                _notifyIcon.ShowBalloonTip(
                    3500,
                    "BT Battery Tray",
                    "Updated automatically to v" + Program.AppVersion + ".",
                    ToolTipIcon.Info);
            }
        }

        private ContextMenuStrip BuildContextMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();

            ToolStripMenuItem openItem = new ToolStripMenuItem("Open Battery Panel");
            openItem.Font = new Font(openItem.Font, FontStyle.Bold);
            openItem.Click += delegate { ShowFlyout(); };
            menu.Items.Add(openItem);

            ToolStripMenuItem refreshItem = new ToolStripMenuItem("Refresh Now");
            refreshItem.Click += delegate { RefreshDevices(false); };
            menu.Items.Add(refreshItem);

            menu.Items.Add(new ToolStripSeparator());

            // Low battery threshold submenu
            ToolStripMenuItem alertMenu = new ToolStripMenuItem("Low Battery Alert");
            int[] thresholds = new int[] { 10, 15, 20, 25, 30, 0 };
            for (int i = 0; i < thresholds.Length; i++)
            {
                int val = thresholds[i];
                string label = val == 0 ? "Off" : string.Format(CultureInfo.InvariantCulture, "At {0}% or below", val);
                ToolStripMenuItem item = new ToolStripMenuItem(label);
                item.Checked = (_settings.LowBatteryThreshold == val);
                item.Click += delegate
                {
                    _settings.LowBatteryThreshold = val;
                    _settings.Save();
                    _alertState.Clear();
                    SyncMenuChecks();
                    RefreshDevices(false);
                };
                _thresholdItems[val] = item;
                alertMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(alertMenu);

            // Earbuds / Headphones auto-disconnect on audio inactivity
            ToolStripMenuItem audioIdleMenu = new ToolStripMenuItem("Earbuds Auto-Disconnect");
            int[] idleOptions = new int[] { 5, 7, 10, 15, 30, 60, 0 };
            for (int i = 0; i < idleOptions.Length; i++)
            {
                int val = idleOptions[i];
                string label = val == 0
                    ? "Off"
                    : string.Format(CultureInfo.InvariantCulture, "After {0} minutes idle", val);
                ToolStripMenuItem item = new ToolStripMenuItem(label);
                item.Checked = (_settings.AudioIdleDisconnectMinutes == val);
                item.Click += delegate
                {
                    _settings.AudioIdleDisconnectMinutes = val;
                    _settings.Save();
                    ResetConnectedAudioIdleTimers();
                    SyncMenuChecks();
                    UpdateFlyout();
                };
                _audioIdleItems[val] = item;
                audioIdleMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(audioIdleMenu);

            // Refresh interval submenu
            ToolStripMenuItem intervalMenu = new ToolStripMenuItem("Refresh Interval");
            int[] intervals = new int[] { 15, 30, 60, 120, 300 };
            string[] intervalLabels = new string[] { "15 seconds", "30 seconds", "1 minute", "2 minutes", "5 minutes" };
            for (int i = 0; i < intervals.Length; i++)
            {
                int secs = intervals[i];
                ToolStripMenuItem item = new ToolStripMenuItem(intervalLabels[i]);
                item.Checked = (_settings.PollIntervalSeconds == secs);
                item.Click += delegate
                {
                    _settings.PollIntervalSeconds = secs;
                    _settings.Save();
                    _pollTimer.Interval = secs * 1000;
                    SyncMenuChecks();
                };
                _intervalItems[secs] = item;
                intervalMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(intervalMenu);

            _showDisconnectedItem = new ToolStripMenuItem("Show Disconnected Devices");
            _showDisconnectedItem.Checked = _settings.ShowDisconnected;
            _showDisconnectedItem.Click += delegate
            {
                _settings.ShowDisconnected = !_settings.ShowDisconnected;
                _settings.Save();
                _showDisconnectedItem.Checked = _settings.ShowDisconnected;
                UpdateFlyout();
            };
            menu.Items.Add(_showDisconnectedItem);

            _startupItem = new ToolStripMenuItem("Start with Windows");
            _startupItem.Checked = StartupHelper.IsEnabled();
            _startupItem.Click += delegate
            {
                bool next = !StartupHelper.IsEnabled();
                StartupHelper.SetEnabled(next);
                _startupItem.Checked = StartupHelper.IsEnabled();
            };
            menu.Items.Add(_startupItem);

            _autoUpdateItem = new ToolStripMenuItem("Auto-Update");
            _autoUpdateItem.Checked = _settings.AutoUpdateEnabled;
            _autoUpdateItem.Click += delegate
            {
                _settings.AutoUpdateEnabled = !_settings.AutoUpdateEnabled;
                _settings.Save();
                _autoUpdateItem.Checked = _settings.AutoUpdateEnabled;
            };
            menu.Items.Add(_autoUpdateItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem checkUpdateItem = new ToolStripMenuItem("Check for Updates Now");
            checkUpdateItem.Click += delegate { TriggerUpdateCheck(true); };
            menu.Items.Add(checkUpdateItem);

            ToolStripMenuItem btSettingsItem = new ToolStripMenuItem("Open Windows Bluetooth Settings");
            btSettingsItem.Click += delegate { OpenBluetoothSettings(); };
            menu.Items.Add(btSettingsItem);

            ToolStripMenuItem diagItem = new ToolStripMenuItem("Copy Diagnostic Info");
            diagItem.Click += delegate { CopyDiagnosticInfo(); };
            menu.Items.Add(diagItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem uninstallItem = new ToolStripMenuItem("Uninstall BT Battery Tray");
            uninstallItem.Click += delegate { PromptAndUninstall(); };
            menu.Items.Add(uninstallItem);

            ToolStripMenuItem exitItem = new ToolStripMenuItem("Exit");
            exitItem.Click += delegate { ExitThread(); };
            menu.Items.Add(exitItem);

            return menu;
        }

        private void SyncMenuChecks()
        {
            foreach (KeyValuePair<int, ToolStripMenuItem> kv in _thresholdItems)
            {
                kv.Value.Checked = (_settings.LowBatteryThreshold == kv.Key);
            }
            foreach (KeyValuePair<int, ToolStripMenuItem> kv in _audioIdleItems)
            {
                kv.Value.Checked = (_settings.AudioIdleDisconnectMinutes == kv.Key);
            }
            foreach (KeyValuePair<int, ToolStripMenuItem> kv in _intervalItems)
            {
                kv.Value.Checked = (_settings.PollIntervalSeconds == kv.Key);
            }
            _showDisconnectedItem.Checked = _settings.ShowDisconnected;
            _startupItem.Checked = StartupHelper.IsEnabled();
            _autoUpdateItem.Checked = _settings.AutoUpdateEnabled;
        }

        private void OnDeviceToggleRequested(object sender, DeviceToggleEventArgs e)
        {
            if (e == null || e.Device == null) return;
            StartDeviceToggle(e.Device, e.Connect, false);
        }

        private void StartDeviceToggle(BluetoothDeviceInfo dev, bool connect, bool autoIdle)
        {
            if (dev == null || _isDisposed) return;
            Guid cid = dev.ContainerId;
            if (_pendingToggleStatus.ContainsKey(cid)) return;

            int idleLimitSnapshot = _settings.AudioIdleDisconnectMinutes;

            // Keep toggled-off device cached & visible so user can always flip it back ON
            _pinnedVisibleContainers[cid] = true;
            _cachedToggledDevices[cid] = CloneDevice(dev);

            _pendingToggleStatus[cid] = connect
                ? "Connecting..."
                : (autoIdle ? "Auto-disconnecting..." : "Disconnecting...");
            _pendingToggleTarget[cid] = connect;
            if (connect)
            {
                _lastAudioActivityUtc[cid] = DateTime.UtcNow;
            }
            UpdateFlyout();

            ThreadPool.QueueUserWorkItem(delegate
            {
                // Auto-idle disconnect never triggers a UAC elevation prompt
                BluetoothConnectionManager.ToggleResult res = BluetoothConnectionManager.ToggleDevice(dev, connect, !autoIdle);

                if (!res.Success)
                {
                    PostToUi(delegate
                    {
                        if (_isDisposed) return;
                        _pendingToggleStatus.Remove(cid);
                        _pendingToggleTarget.Remove(cid);
                        if (autoIdle)
                        {
                            // Back off so a transient audio disconnect error does not retry rapidly
                            _lastAudioActivityUtc[cid] = DateTime.UtcNow;
                        }
                        else
                        {
                            _notifyIcon.ShowBalloonTip(3500, "BT Battery Tray", res.Message, ToolTipIcon.Warning);
                        }
                        RefreshDevices(false);
                    });
                    return;
                }

                // Multi-stage verification so UI updates as soon as Windows completes Bluetooth state transition
                int[] delaysMs = new int[] { 1200, 1800, 2500 };
                for (int step = 0; step < delaysMs.Length; step++)
                {
                    Thread.Sleep(delaysMs[step]);
                    bool isLast = (step == delaysMs.Length - 1);
                    bool done = false;
                    ManualResetEventSlim wait = new ManualResetEventSlim(false);
                    PostToUi(delegate
                    {
                        try
                        {
                            if (_isDisposed)
                            {
                                done = true;
                                return;
                            }
                            RefreshDevices(false);
                            BluetoothDeviceInfo current = FindDeviceByContainer(cid);
                            if (current != null && current.IsConnected == connect)
                            {
                                _pendingToggleStatus.Remove(cid);
                                _pendingToggleTarget.Remove(cid);
                                if (connect)
                                {
                                    _pinnedVisibleContainers.Remove(cid);
                                    _cachedToggledDevices.Remove(cid);
                                    if (current.IsAudioDevice())
                                    {
                                        _lastAudioActivityUtc[cid] = DateTime.UtcNow;
                                    }
                                }
                                else
                                {
                                    _lastAudioActivityUtc.Remove(cid);
                                    if (autoIdle)
                                    {
                                        _notifyIcon.ShowBalloonTip(
                                            5000,
                                            "Battery Saver",
                                            string.Format(
                                                CultureInfo.InvariantCulture,
                                                "{0} disconnected after {1} min idle. Click to reconnect.",
                                                dev.Name,
                                                idleLimitSnapshot),
                                            ToolTipIcon.Info);
                                    }
                                }
                                UpdateFlyout();
                                done = true;
                            }
                            else if (isLast)
                            {
                                _pendingToggleStatus.Remove(cid);
                                _pendingToggleTarget.Remove(cid);
                                if (autoIdle)
                                {
                                    _lastAudioActivityUtc[cid] = DateTime.UtcNow;
                                }
                                UpdateFlyout();
                            }
                        }
                        finally
                        {
                            wait.Set();
                        }
                    });
                    wait.Wait(3000);
                    wait.Dispose();
                    if (done) break;
                }
            });
        }

        private void CheckAudioIdleDevices()
        {
            if (_isDisposed || _settings.AudioIdleDisconnectMinutes <= 0) return;

            List<BluetoothDeviceInfo> candidates = new List<BluetoothDeviceInfo>();
            DateTime now = DateTime.UtcNow;
            for (int i = 0; i < _devices.Count; i++)
            {
                BluetoothDeviceInfo d = _devices[i];
                if (d.IsConnected && d.IsAudioDevice() && !_pendingToggleStatus.ContainsKey(d.ContainerId))
                {
                    if (!_lastAudioActivityUtc.ContainsKey(d.ContainerId))
                    {
                        _lastAudioActivityUtc[d.ContainerId] = now;
                    }
                    candidates.Add(CloneDevice(d));
                }
            }

            if (candidates.Count == 0) return;
            if (Interlocked.CompareExchange(ref _audioCheckInFlight, 1, 0) != 0) return;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Dictionary<Guid, bool> activeMap = new Dictionary<Guid, bool>();
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        BluetoothDeviceInfo d = candidates[i];
                        activeMap[d.ContainerId] = BluetoothConnectionManager.HasActiveAudio(d.ContainerId, d.Name);
                    }

                    PostToUi(delegate
                    {
                        if (_isDisposed) return;
                        ProcessAudioActivityResults(activeMap);
                    });
                }
                finally
                {
                    Interlocked.Exchange(ref _audioCheckInFlight, 0);
                }
            });
        }

        private void ProcessAudioActivityResults(Dictionary<Guid, bool> activeMap)
        {
            if (_isDisposed || activeMap == null) return;
            int limitMins = _settings.AudioIdleDisconnectMinutes;
            DateTime now = DateTime.UtcNow;
            bool refreshVisibleFlyout = false;

            foreach (KeyValuePair<Guid, bool> kv in activeMap)
            {
                Guid cid = kv.Key;
                BluetoothDeviceInfo dev = FindDeviceByContainer(cid);
                if (dev == null || !dev.IsConnected || _pendingToggleStatus.ContainsKey(cid))
                {
                    continue;
                }

                if (kv.Value)
                {
                    _lastAudioActivityUtc[cid] = now;
                    refreshVisibleFlyout = true;
                }
                else
                {
                    DateTime lastActive;
                    if (!_lastAudioActivityUtc.TryGetValue(cid, out lastActive))
                    {
                        _lastAudioActivityUtc[cid] = now;
                        lastActive = now;
                    }

                    double elapsedMinutes = (now - lastActive).TotalMinutes;
                    if (limitMins > 0 && elapsedMinutes >= limitMins)
                    {
                        StartDeviceToggle(dev, false, true);
                    }
                    else
                    {
                        refreshVisibleFlyout = true;
                    }
                }
            }

            if (refreshVisibleFlyout && _flyout.Visible)
            {
                UpdateFlyout();
            }
        }

        private void ResetConnectedAudioIdleTimers()
        {
            DateTime now = DateTime.UtcNow;
            for (int i = 0; i < _devices.Count; i++)
            {
                BluetoothDeviceInfo d = _devices[i];
                if (d.IsConnected && d.IsAudioDevice())
                {
                    _lastAudioActivityUtc[d.ContainerId] = now;
                }
            }
        }

        private Dictionary<Guid, int> BuildIdleMinutesMap()
        {
            Dictionary<Guid, int> map = new Dictionary<Guid, int>();
            if (_settings.AudioIdleDisconnectMinutes <= 0) return map;

            DateTime now = DateTime.UtcNow;
            for (int i = 0; i < _devices.Count; i++)
            {
                BluetoothDeviceInfo d = _devices[i];
                DateTime lastActive;
                if (d.IsConnected && d.IsAudioDevice() && _lastAudioActivityUtc.TryGetValue(d.ContainerId, out lastActive))
                {
                    int mins = (int)Math.Floor((now - lastActive).TotalMinutes);
                    if (mins < 0) mins = 0;
                    map[d.ContainerId] = mins;
                }
            }
            return map;
        }

        private static BluetoothDeviceInfo CloneDevice(BluetoothDeviceInfo src)
        {
            BluetoothDeviceInfo copy = new BluetoothDeviceInfo();
            copy.ContainerId = src.ContainerId;
            copy.Name = src.Name;
            copy.BatteryPercent = src.BatteryPercent;
            copy.IsConnected = src.IsConnected;
            copy.Category = src.Category;
            copy.Transport = src.Transport;
            copy.LastUpdated = src.LastUpdated;
            copy.InstanceSummary = src.InstanceSummary;
            copy.BluetoothAddress = src.BluetoothAddress;
            copy.IsPnpDisabled = src.IsPnpDisabled;
            copy.RootInstanceIds = src.RootInstanceIds != null
                ? new List<string>(src.RootInstanceIds)
                : new List<string>();
            return copy;
        }

        private BluetoothDeviceInfo FindDeviceByContainer(Guid cid)
        {
            for (int i = 0; i < _devices.Count; i++)
            {
                if (_devices[i].ContainerId == cid) return _devices[i];
            }
            return null;
        }

        private void UpdateFlyout()
        {
            _flyout.UpdateData(
                _devices,
                _settings,
                _lastUpdated,
                _pendingToggleStatus,
                _pinnedVisibleContainers,
                BuildIdleMinutesMap());
        }

        private void TriggerUpdateCheck(bool userInitiated)
        {
            AppSettings snapshot = _settings;
            ThreadPool.QueueUserWorkItem(delegate
            {
                AutoUpdater.UpdateCheckStatus status = AutoUpdater.CheckAndApply(snapshot);
                PostToUi(delegate
                {
                    if (_isDisposed) return;
                    if (status == AutoUpdater.UpdateCheckStatus.UpdateApplying)
                    {
                        ExitThread();
                    }
                    else if (userInitiated)
                    {
                        if (status == AutoUpdater.UpdateCheckStatus.UpToDate)
                        {
                            _notifyIcon.ShowBalloonTip(
                                3000,
                                "BT Battery Tray",
                                "Already up to date (v" + Program.AppVersion + ").",
                                ToolTipIcon.Info);
                        }
                        else if (status == AutoUpdater.UpdateCheckStatus.Failed)
                        {
                            _notifyIcon.ShowBalloonTip(
                                3500,
                                "BT Battery Tray",
                                "Could not reach update server. Check internet connection.",
                                ToolTipIcon.Warning);
                        }
                    }
                });
            });
        }

        private void PostToUi(MethodInvoker action)
        {
            if (_isDisposed) return;
            if (_uiContext != null)
            {
                _uiContext.Post(delegate { action(); }, null);
            }
            else if (_flyout != null && _flyout.IsHandleCreated)
            {
                _flyout.BeginInvoke(action);
            }
        }

        private void PromptAndUninstall()
        {
            DialogResult res = MessageBox.Show(
                "Remove BT Battery Tray from Windows Startup and delete all app files?",
                "Uninstall BT Battery Tray",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (res == DialogResult.Yes)
            {
                AutoUpdater.UninstallSelf();
                ExitThread();
            }
        }

        private void OnTrayMouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;

            // Avoid reopening if clicking the tray icon just closed the flyout
            if (_flyout.Visible)
            {
                _flyout.Hide();
                return;
            }
            if ((DateTime.UtcNow - _flyout.LastDeactivatedUtc).TotalMilliseconds < 250)
            {
                return;
            }

            RefreshDevices(false);
            ShowFlyout();
        }

        private void OnBalloonClicked(object sender, EventArgs e)
        {
            ShowFlyout();
        }

        private void OnDeviceChanged(object sender, EventArgs e)
        {
            _debounceTimer.Stop();
            _debounceTimer.Start();
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Color)
            {
                UpdateTrayVisuals();
                UpdateFlyout();
            }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                PostToUi(delegate
                {
                    if (_isDisposed) return;
                    ResetConnectedAudioIdleTimers();
                    RefreshDevices(false);
                });
            }
        }

        private void ShowFlyout()
        {
            UpdateFlyout();
            _flyout.ShowNearTray();
        }

        private void RefreshDevices(bool isInitialScan)
        {
            try
            {
                string diag;
                List<BluetoothDeviceInfo> scanned = BluetoothBatteryScanner.Scan(out diag);

                // Ensure any device the user toggled OFF remains available to toggle back ON
                HashSet<Guid> present = new HashSet<Guid>();
                for (int i = 0; i < scanned.Count; i++)
                {
                    BluetoothDeviceInfo d = scanned[i];
                    present.Add(d.ContainerId);
                    if (_cachedToggledDevices.ContainsKey(d.ContainerId))
                    {
                        // Refresh cached copy with live PnP data
                        _cachedToggledDevices[d.ContainerId] = CloneDevice(d);
                    }
                    bool targetConn;
                    if (_pendingToggleTarget.TryGetValue(d.ContainerId, out targetConn) && d.IsConnected == targetConn)
                    {
                        _pendingToggleStatus.Remove(d.ContainerId);
                        _pendingToggleTarget.Remove(d.ContainerId);
                    }
                }

                foreach (KeyValuePair<Guid, BluetoothDeviceInfo> kv in _cachedToggledDevices)
                {
                    if (!present.Contains(kv.Key))
                    {
                        BluetoothDeviceInfo fallback = CloneDevice(kv.Value);
                        fallback.IsConnected = false;
                        scanned.Add(fallback);
                    }
                }

                _devices = scanned;
                _lastDiagnosticReport = diag;
                _lastUpdated = DateTime.Now;

                // Track connected audio devices so idle timers start fresh on each new connection
                HashSet<Guid> connectedAudio = new HashSet<Guid>();
                DateTime nowUtc = DateTime.UtcNow;
                for (int i = 0; i < _devices.Count; i++)
                {
                    BluetoothDeviceInfo d = _devices[i];
                    if (d.IsConnected && d.IsAudioDevice())
                    {
                        connectedAudio.Add(d.ContainerId);
                        if (!_lastAudioActivityUtc.ContainsKey(d.ContainerId))
                        {
                            _lastAudioActivityUtc[d.ContainerId] = nowUtc;
                        }
                    }
                }
                List<Guid> staleAudio = new List<Guid>();
                foreach (Guid cid in _lastAudioActivityUtc.Keys)
                {
                    if (!connectedAudio.Contains(cid))
                    {
                        staleAudio.Add(cid);
                    }
                }
                for (int i = 0; i < staleAudio.Count; i++)
                {
                    _lastAudioActivityUtc.Remove(staleAudio[i]);
                }

                UpdateTrayVisuals();
                UpdateFlyout();
                CheckLowBatteryAlerts(isInitialScan);
            }
            catch
            {
                // Keep running resiliently on transient PnP errors
            }
        }

        private void UpdateTrayVisuals()
        {
            int? lowest = null;
            bool anyLow = false;
            List<string> tooltipParts = new List<string>();

            for (int i = 0; i < _devices.Count; i++)
            {
                BluetoothDeviceInfo d = _devices[i];
                if (!d.IsConnected) continue;

                if (!lowest.HasValue || d.BatteryPercent < lowest.Value)
                {
                    lowest = d.BatteryPercent;
                }
                if (_settings.LowBatteryThreshold > 0 && d.BatteryPercent <= _settings.LowBatteryThreshold)
                {
                    anyLow = true;
                }

                tooltipParts.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} {1}%",
                    d.GetShortLabel(),
                    d.BatteryPercent));
            }

            // Build concise tooltip (strictly <= 63 chars for .NET Framework 4.x NotifyIcon!)
            string tooltip;
            if (tooltipParts.Count == 0)
            {
                tooltip = "BT Battery: No connected devices";
            }
            else
            {
                tooltip = string.Join(" | ", tooltipParts.ToArray());
                if (tooltip.Length > 63)
                {
                    tooltip = tooltip.Substring(0, 60) + "...";
                }
            }
            _notifyIcon.Text = tooltip;

            // Render dynamic tray icon and safely dispose previous HICON
            IntPtr newHIcon;
            bool lightTaskbar = ThemeHelper.IsSystemLightTheme();
            Icon newIcon = TrayIconRenderer.CreateIcon(lowest, anyLow, lightTaskbar, out newHIcon);

            Icon oldIcon = _currentIcon;
            IntPtr oldHIcon = _currentHIcon;

            _currentIcon = newIcon;
            _currentHIcon = newHIcon;
            _notifyIcon.Icon = newIcon;

            if (oldIcon != null) oldIcon.Dispose();
            if (oldHIcon != IntPtr.Zero) NativeMethods.DestroyIcon(oldHIcon);
        }

        private void CheckLowBatteryAlerts(bool isInitialScan)
        {
            int threshold = _settings.LowBatteryThreshold;
            if (threshold <= 0) return;

            List<string> lowMessages = new List<string>();

            for (int i = 0; i < _devices.Count; i++)
            {
                BluetoothDeviceInfo d = _devices[i];
                if (!d.IsConnected) continue;

                int prevState = 0;
                _alertState.TryGetValue(d.ContainerId, out prevState);

                if (d.BatteryPercent <= 10 && threshold >= 10)
                {
                    if (prevState < 2)
                    {
                        _alertState[d.ContainerId] = 2;
                        lowMessages.Add(string.Format(
                            CultureInfo.InvariantCulture,
                            "{0} is critically low ({1}%)",
                            d.Name,
                            d.BatteryPercent));
                    }
                }
                else if (d.BatteryPercent <= threshold)
                {
                    if (prevState < 1)
                    {
                        _alertState[d.ContainerId] = 1;
                        lowMessages.Add(string.Format(
                            CultureInfo.InvariantCulture,
                            "{0} is at {1}% \u2014 time to recharge",
                            d.Name,
                            d.BatteryPercent));
                    }
                }
                else if (d.BatteryPercent >= threshold + 5)
                {
                    // Reset hysteresis after device has been recharged
                    _alertState[d.ContainerId] = 0;
                }
            }

            if (lowMessages.Count > 0)
            {
                string title = lowMessages.Count == 1
                    ? "Low Bluetooth Battery"
                    : "Low Bluetooth Batteries";
                string body = string.Join("\r\n", lowMessages.ToArray());
                _notifyIcon.ShowBalloonTip(6000, title, body, ToolTipIcon.Warning);
            }
        }

        private static void OpenBluetoothSettings()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("ms-settings:bluetooth");
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch
            {
            }
        }

        private void CopyDiagnosticInfo()
        {
            try
            {
                RefreshDevices(false);
                if (!string.IsNullOrEmpty(_lastDiagnosticReport))
                {
                    Clipboard.SetText(_lastDiagnosticReport);
                    _notifyIcon.ShowBalloonTip(
                        3500,
                        "BT Battery Tray",
                        "Diagnostic device info copied to clipboard.",
                        ToolTipIcon.Info);
                }
            }
            catch
            {
            }
        }

        protected override void ExitThreadCore()
        {
            _isDisposed = true;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _pollTimer.Stop();
            _pollTimer.Dispose();
            _debounceTimer.Stop();
            _debounceTimer.Dispose();
            _audioActivityTimer.Stop();
            _audioActivityTimer.Dispose();
            _updateTimer.Stop();
            _updateTimer.Dispose();
            _msgWindow.Dispose();
            _flyout.Dispose();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _menu.Dispose();
            if (_currentIcon != null) _currentIcon.Dispose();
            if (_currentHIcon != IntPtr.Zero) NativeMethods.DestroyIcon(_currentHIcon);
            base.ExitThreadCore();
        }
    }
}
