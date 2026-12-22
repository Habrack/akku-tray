using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace AkkuTray
{
    public enum DeviceKind
    {
        Generic,
        Mouse,
        Headset,
        Keyboard,
        Gamepad
    }

    public enum BatteryState
    {
        Discharging,
        Charging,
        Full,
        Low,
        Bluetooth
    }

    public class BatteryDevice
    {
        public string Id;
        public string Name;
        public string Source;       // "Bluetooth", "Logitech HID++", "Jabra USB"
        public DeviceKind Kind;
        public int Percent = -1;    // -1 = unknown
        public bool IsCharging;
        public bool IsConnected;
        public DateTime LastUpdated;
        public BatteryState State;
    }

    // =========================================================================
    // Localization (German / English, with system auto-detection)
    // =========================================================================
    static class Loc
    {
        static volatile string _langSetting = "auto"; // "auto", "de", "en"

        public static string LanguageSetting
        {
            get { return _langSetting; }
            set
            {
                string v = (value ?? "auto").Trim().ToLowerInvariant();
                if (v != "de" && v != "en") v = "auto";
                _langSetting = v;
            }
        }

        public static bool IsGerman
        {
            get
            {
                string cur = _langSetting;
                if (cur == "de") return true;
                if (cur == "en") return false;
                return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("de", StringComparison.OrdinalIgnoreCase);
            }
        }

        public static string FormatState(BatteryState state)
        {
            switch (state)
            {
                case BatteryState.Charging: return T("state_charging");
                case BatteryState.Full: return T("state_full");
                case BatteryState.Low: return T("state_low");
                case BatteryState.Bluetooth: return "Bluetooth";
                default: return T("state_battery");
            }
        }

        public static string T(string key)
        {
            bool de = IsGerman;
            switch (key)
            {
                case "settings_title": return de ? "AkkuTray — Einstellungen" : "AkkuTray — Settings";
                case "settings_header": return de ? "Erkannte Akkugeräte (Haken = in der Taskleiste anzeigen):" : "Detected battery devices (checked = show in taskbar):";
                case "col_device": return de ? "Gerät" : "Device";
                case "col_source": return de ? "Quelle" : "Source";
                case "col_status": return "Status";
                case "btn_scan": return de ? "Jetzt neu suchen" : "Scan now";
                case "btn_scanning": return de ? "Suche läuft..." : "Scanning...";
                case "btn_forget_offline": return de ? "Offline-Geräte entfernen" : "Remove offline devices";
                case "chk_autostart": return de ? "Mit Windows starten (kopiert EXE nach AppData\\Local\\AkkuTray)" : "Start with Windows (copies EXE to AppData\\Local\\AkkuTray)";
                case "chk_low_warn": return de ? "Warnung bei niedrigem Akku unter:" : "Low battery warning below:";
                case "lbl_interval": return de ? "Aktualisieren alle:" : "Refresh every:";
                case "lbl_seconds": return de ? "Sekunden" : "seconds";
                case "lbl_language": return de ? "Sprache / Language:" : "Language / Sprache:";
                case "lang_auto": return de ? "Automatisch (System)" : "Automatic (System)";
                case "btn_close": return de ? "Schließen" : "Close";
                case "menu_no_devices": return de ? "Keine Akkugeräte erkannt" : "No battery devices detected";
                case "menu_settings": return de ? "Einstellungen..." : "Settings...";
                case "menu_refresh": return de ? "Jetzt aktualisieren" : "Refresh now";
                case "menu_exit": return de ? "Beenden" : "Exit";
                case "fallback_tooltip": return de ? "AkkuTray — Rechtsklick für Einstellungen" : "AkkuTray — Right-click for Settings";
                case "status_offline_standby": return "Offline / Standby";
                case "status_offline": return "Offline";
                case "status_last_seen": return de ? "Stand" : "Last seen";
                case "state_charging": return de ? "Lädt" : "Charging";
                case "state_full": return de ? "Voll geladen" : "Fully charged";
                case "state_low": return de ? "Akku schwach" : "Low battery";
                case "state_battery": return de ? "Akku" : "Battery";
                case "warn_low_title": return de ? "Akku niedrig: " : "Low battery: ";
                case "err_autostart": return de ? "Autostart konnte nicht geändert werden: " : "Could not update autostart: ";
                case "bt_generic_name": return de ? "Bluetooth-Gerät" : "Bluetooth Device";
                case "logi_generic_name": return de ? "Logitech-Gerät" : "Logitech Device";
                case "jabra_generic_name": return de ? "Jabra-Gerät" : "Jabra Device";
                default: return key;
            }
        }
    }

    // =========================================================================
    // Persistent Configuration (%LOCALAPPDATA%\AkkuTray\config.ini)
    // =========================================================================
    public class AppConfig
    {
        public HashSet<string> HiddenDeviceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> KnownDeviceNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> KnownDeviceSources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, DeviceKind> KnownDeviceKinds = new Dictionary<string, DeviceKind>(StringComparer.OrdinalIgnoreCase);
        public bool LowBatteryWarning = true;
        public int LowBatteryThreshold = 20;
        public int PollIntervalSeconds = 30;
        public string Language = "auto"; // "auto", "de", "en"

        public static string GetAppDataDir()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AkkuTray");
        }

        public static string GetInstalledExePath()
        {
            return Path.Combine(GetAppDataDir(), "AkkuTray.exe");
        }

        public static string GetConfigPath()
        {
            return Path.Combine(GetAppDataDir(), "config.ini");
        }

        static string SanitizeField(string s, bool stripPipe)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string r = s.Replace("\r", "").Replace("\n", "");
            if (stripPipe) r = r.Replace("|", "_");
            return r;
        }

        public static AppConfig Load()
        {
            var cfg = new AppConfig();
            try
            {
                string path = GetConfigPath();
                if (!File.Exists(path)) return cfg;
                foreach (string rawLine in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = rawLine.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    if (key == "LowBatteryWarning")
                    {
                        bool b;
                        if (bool.TryParse(val, out b)) cfg.LowBatteryWarning = b;
                    }
                    else if (key == "LowBatteryThreshold")
                    {
                        int n;
                        if (int.TryParse(val, out n)) cfg.LowBatteryThreshold = Math.Max(5, Math.Min(50, n));
                    }
                    else if (key == "PollIntervalSeconds")
                    {
                        int n;
                        if (int.TryParse(val, out n)) cfg.PollIntervalSeconds = Math.Max(10, Math.Min(600, n));
                    }
                    else if (key == "Language")
                    {
                        string lv = val.ToLowerInvariant();
                        if (lv == "auto" || lv == "de" || lv == "en") cfg.Language = lv;
                    }
                    else if (key == "Hidden")
                    {
                        if (!string.IsNullOrEmpty(val)) cfg.HiddenDeviceIds.Add(val);
                    }
                    else if (key == "Known")
                    {
                        // Format: id|kind|source|name
                        string[] parts = val.Split(new[] { '|' }, 4);
                        if (parts.Length == 4 && !string.IsNullOrEmpty(parts[0]))
                        {
                            cfg.KnownDeviceNames[parts[0]] = parts[3];
                            cfg.KnownDeviceSources[parts[0]] = parts[2];
                            DeviceKind dk;
                            if (Enum.TryParse(parts[1], true, out dk))
                                cfg.KnownDeviceKinds[parts[0]] = dk;
                        }
                    }
                }
            }
            catch { }
            return cfg;
        }

        public void Save()
        {
            try
            {
                string dir = GetAppDataDir();
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                var lines = new List<string>
                {
                    "# AkkuTray Configuration",
                    "Language=" + Language,
                    "LowBatteryWarning=" + LowBatteryWarning,
                    "LowBatteryThreshold=" + LowBatteryThreshold,
                    "PollIntervalSeconds=" + PollIntervalSeconds
                };

                foreach (string id in HiddenDeviceIds.OrderBy(x => x))
                    lines.Add("Hidden=" + SanitizeField(id, false));

                foreach (var kv in KnownDeviceNames.OrderBy(x => x.Key))
                {
                    string safeId = SanitizeField(kv.Key, true);
                    string safeSrc = SanitizeField(KnownDeviceSources.ContainsKey(kv.Key) ? KnownDeviceSources[kv.Key] : "", true);
                    DeviceKind dk = KnownDeviceKinds.ContainsKey(kv.Key) ? KnownDeviceKinds[kv.Key] : DeviceKind.Generic;
                    string safeName = SanitizeField(kv.Value, false);
                    lines.Add(string.Format("Known={0}|{1}|{2}|{3}", safeId, dk, safeSrc, safeName));
                }

                // Atomic write via temporary file
                string targetPath = GetConfigPath();
                string tmpPath = targetPath + ".tmp";
                File.WriteAllLines(tmpPath, lines, Encoding.UTF8);
                if (File.Exists(targetPath))
                    File.Replace(tmpPath, targetPath, null);
                else
                    File.Move(tmpPath, targetPath);
            }
            catch { }
        }
    }

    static class DeviceKindHelper
    {
        public static DeviceKind InferFromName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return DeviceKind.Generic;
            string n = name.ToLowerInvariant();
            if (n.Contains("mouse") || n.Contains("maus") || n.Contains("mx master") || n.Contains("mx anywhere") || n.Contains("mx vertical") || n.Contains("lift") || n.Contains("trackball") || n.Contains("superlight") || n.Contains("deathadder") || n.Contains("basilisk") || n.Contains("viper"))
                return DeviceKind.Mouse;
            if (n.Contains("headset") || n.Contains("headphone") || n.Contains("kopfhörer") || n.Contains("jabra") || n.Contains("evolve") || n.Contains("airpod") || n.Contains("buds") || n.Contains("earbud") || n.Contains("bose") || n.Contains("wh-1000") || n.Contains("wf-1000") || n.Contains("sony") || n.Contains("sennheiser") || n.Contains("hands-free") || n.Contains("audio"))
                return DeviceKind.Headset;
            if (n.Contains("keyboard") || n.Contains("tastatur") || n.Contains("mx keys") || n.Contains("keychron") || n.Contains("k380") || n.Contains("k860"))
                return DeviceKind.Keyboard;
            if (n.Contains("controller") || n.Contains("gamepad") || n.Contains("xbox") || n.Contains("dualsense") || n.Contains("dualshock"))
                return DeviceKind.Gamepad;
            return DeviceKind.Generic;
        }
    }

    // =========================================================================
    // Provider 1: Universal Windows Bluetooth PnP Battery (SetupAPI)
    // Reads DEVPKEY_Bluetooth_Battery {104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2
    // =========================================================================
    static class BluetoothBatteryProvider
    {
        const uint DIGCF_PRESENT = 0x02;
        const uint DIGCF_ALLCLASSES = 0x04;

        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVINFO_DATA
        {
            public int cbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct DEVPROPKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        static readonly DEVPROPKEY DEVPKEY_Bluetooth_Battery = new DEVPROPKEY
        {
            fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"),
            pid = 2
        };

        static readonly DEVPROPKEY DEVPKEY_Device_FriendlyName = new DEVPROPKEY
        {
            fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
            pid = 14
        };

        static readonly DEVPROPKEY DEVPKEY_Device_DeviceDesc = new DEVPROPKEY
        {
            fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
            pid = 2
        };

        static readonly DEVPROPKEY DEVPKEY_Device_Class = new DEVPROPKEY
        {
            fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
            pid = 9
        };

        static readonly DEVPROPKEY DEVPKEY_Device_IsConnected = new DEVPROPKEY
        {
            fmtid = new Guid("83DA6326-97A6-4088-9453-A1923F573B29"),
            pid = 15
        };

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr SetupDiGetClassDevs(IntPtr ClassGuid, string Enumerator, IntPtr hwndParent, uint Flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInfo(IntPtr DeviceInfoSet, uint MemberIndex, ref SP_DEVINFO_DATA DeviceInfoData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiGetDeviceInstanceId(IntPtr DeviceInfoSet, ref SP_DEVINFO_DATA DeviceInfoData, StringBuilder DeviceInstanceId, int DeviceInstanceIdSize, out int RequiredSize);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiGetDeviceProperty(IntPtr DeviceInfoSet, ref SP_DEVINFO_DATA DeviceInfoData, ref DEVPROPKEY PropertyKey, out uint PropertyType, byte[] PropertyBuffer, int PropertyBufferSize, out int RequiredSize, uint Flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

        static readonly Regex MacRegex = new Regex(@"(?:DEV_|BLUETOOTHDEVICE_|&)([0-9A-F]{12})(?:_|\\|$)", RegexOptions.IgnoreCase);

        static string GetStringProp(IntPtr set, ref SP_DEVINFO_DATA dev, DEVPROPKEY key)
        {
            uint propType;
            int req = 0;
            SetupDiGetDeviceProperty(set, ref dev, ref key, out propType, null, 0, out req, 0);
            if (req <= 2) return null;
            byte[] buf = new byte[req];
            if (SetupDiGetDeviceProperty(set, ref dev, ref key, out propType, buf, buf.Length, out req, 0))
            {
                return Encoding.Unicode.GetString(buf).TrimEnd('\0').Trim();
            }
            return null;
        }

        static int? GetByteProp(IntPtr set, ref SP_DEVINFO_DATA dev, DEVPROPKEY key)
        {
            uint propType;
            int req = 0;
            byte[] buf = new byte[16];
            if (SetupDiGetDeviceProperty(set, ref dev, ref key, out propType, buf, buf.Length, out req, 0))
            {
                if (req >= 1) return buf[0];
            }
            return null;
        }

        static bool? GetBoolProp(IntPtr set, ref SP_DEVINFO_DATA dev, DEVPROPKEY key)
        {
            uint propType;
            int req = 0;
            byte[] buf = new byte[4];
            if (SetupDiGetDeviceProperty(set, ref dev, ref key, out propType, buf, buf.Length, out req, 0))
            {
                if (req >= 1) return buf[0] != 0;
            }
            return null;
        }

        static string CleanBluetoothName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return Loc.T("bt_generic_name");
            string s = name.Trim();
            s = Regex.Replace(s, @"\s+Hands-Free(\s+AG|\s+HF)?$", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s+AVRCP-Transport$", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s+Nr\.\s*\d+$", "", RegexOptions.IgnoreCase);
            return s.Trim();
        }

        public static List<BatteryDevice> ReadAll()
        {
            var byMac = new Dictionary<string, BatteryDevice>(StringComparer.OrdinalIgnoreCase);
            var priority = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            try
            {
                IntPtr infoSet = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_ALLCLASSES);
                if (infoSet == IntPtr.Zero || infoSet == new IntPtr(-1)) return new List<BatteryDevice>();

                try
                {
                    uint index = 0;
                    var idBuf = new StringBuilder(512);
                    while (true)
                    {
                        var dev = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA)) };
                        if (!SetupDiEnumDeviceInfo(infoSet, index++, ref dev)) break;

                        int req;
                        idBuf.Clear();
                        if (!SetupDiGetDeviceInstanceId(infoSet, ref dev, idBuf, idBuf.Capacity, out req)) continue;
                        string instId = idBuf.ToString();
                        string upper = instId.ToUpperInvariant();
                        if (!upper.StartsWith("BTHENUM\\") && !upper.StartsWith("BTHLE\\") && !upper.StartsWith("BTHLEDEVICE\\"))
                            continue;

                        int? bat = GetByteProp(infoSet, ref dev, DEVPKEY_Bluetooth_Battery);
                        if (!bat.HasValue || bat.Value > 100) continue;

                        bool? isConn = GetBoolProp(infoSet, ref dev, DEVPKEY_Device_IsConnected);
                        if (isConn.HasValue && !isConn.Value) continue;

                        string rawName = GetStringProp(infoSet, ref dev, DEVPKEY_Device_FriendlyName)
                                      ?? GetStringProp(infoSet, ref dev, DEVPKEY_Device_DeviceDesc)
                                      ?? Loc.T("bt_generic_name");
                        string devClass = GetStringProp(infoSet, ref dev, DEVPKEY_Device_Class) ?? "";

                        string mac = null;
                        var m = MacRegex.Match(upper);
                        if (m.Success) mac = m.Groups[1].Value;
                        string key = mac != null ? ("bt:" + mac) : ("bt:" + CleanBluetoothName(rawName).ToLowerInvariant());

                        int score = 1;
                        if (upper.StartsWith("BTHLE\\")) score += 3;
                        if (devClass.Equals("Bluetooth", StringComparison.OrdinalIgnoreCase)) score += 2;
                        if (!rawName.ToLowerInvariant().Contains("hands-free")) score += 2;

                        int existingScore;
                        if (!priority.TryGetValue(key, out existingScore) || score > existingScore)
                        {
                            string cleanName = CleanBluetoothName(rawName);
                            priority[key] = score;
                            byMac[key] = new BatteryDevice
                            {
                                Id = key,
                                Name = cleanName,
                                Source = "Bluetooth",
                                Kind = DeviceKindHelper.InferFromName(rawName),
                                Percent = bat.Value,
                                IsCharging = false,
                                IsConnected = true,
                                LastUpdated = DateTime.Now,
                                State = BatteryState.Bluetooth
                            };
                        }
                    }
                }
                finally
                {
                    SetupDiDestroyDeviceInfoList(infoSet);
                }
            }
            catch { }

            return byMac.Values.ToList();
        }
    }

    // =========================================================================
    // Provider 2: Logitech HID++ 2.0 (Bolt / Unifying / Lightspeed — any device)
    // =========================================================================
    static class LogitechHidppProvider
    {
        static readonly Guid GUID_DEVINTERFACE_HID = new Guid("4D1E55B2-F16F-11CF-88CB-001111000030");
        const uint DIGCF_PRESENT = 0x02, DIGCF_DEVICEINTERFACE = 0x10;
        const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
        const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3;
        const uint FILE_FLAG_OVERLAPPED = 0x40000000;

        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct HIDD_ATTRIBUTES
        {
            public int Size;
            public ushort VendorID, ProductID, VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct HIDP_CAPS
        {
            public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices;
            public ushort NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)]
        static extern IntPtr SetupDiGetClassDevs(ref Guid ClassGuid, IntPtr Enumerator, IntPtr hwndParent, uint Flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr DeviceInfoSet, IntPtr DeviceInfoData, ref Guid InterfaceClassGuid, uint MemberIndex, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData);

        [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)]
        static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr DeviceInfoSet, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData, IntPtr DeviceInterfaceDetailData, uint DeviceInterfaceDetailDataSize, out uint RequiredSize, IntPtr DeviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CancelIoEx(SafeFileHandle hFile, IntPtr lpOverlapped);

        [DllImport("hid.dll", SetLastError = true)]
        static extern bool HidD_GetAttributes(SafeFileHandle HidDeviceObject, ref HIDD_ATTRIBUTES Attributes);

        [DllImport("hid.dll", SetLastError = true)]
        static extern bool HidD_GetPreparsedData(SafeFileHandle HidDeviceObject, out IntPtr PreparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        static extern bool HidD_FreePreparsedData(IntPtr PreparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        static extern int HidP_GetCaps(IntPtr PreparsedData, out HIDP_CAPS Capabilities);

        [DllImport("hid.dll", SetLastError = true)]
        static extern bool HidD_FlushQueue(SafeFileHandle HidDeviceObject);

        class HidEndpoint
        {
            public string Path;
            public ushort Pid;
        }

        static List<HidEndpoint> FindLogitechHidppEndpoints()
        {
            var result = new List<HidEndpoint>();
            Guid hidGuid = GUID_DEVINTERFACE_HID;
            IntPtr infoSet = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (infoSet == IntPtr.Zero || infoSet == new IntPtr(-1)) return result;

            try
            {
                uint index = 0;
                while (true)
                {
                    var iface = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA)) };
                    if (!SetupDiEnumDeviceInterfaces(infoSet, IntPtr.Zero, ref hidGuid, index++, ref iface)) break;

                    uint req;
                    SetupDiGetDeviceInterfaceDetail(infoSet, ref iface, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    if (req == 0) continue;

                    IntPtr buf = Marshal.AllocHGlobal((int)req);
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(infoSet, ref iface, buf, req, out req, IntPtr.Zero))
                        {
                            string path = Marshal.PtrToStringAuto(IntPtr.Add(buf, 4));
                            if (path.ToUpperInvariant().Contains("VID_046D"))
                            {
                                using (var h = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero))
                                {
                                    if (!h.IsInvalid)
                                    {
                                        var attrs = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES)) };
                                        HidD_GetAttributes(h, ref attrs);
                                        IntPtr ppd;
                                        HIDP_CAPS caps;
                                        if (HidD_GetPreparsedData(h, out ppd))
                                        {
                                            HidP_GetCaps(ppd, out caps);
                                            HidD_FreePreparsedData(ppd);
                                            if (caps.UsagePage == 0xFF00 && caps.OutputReportByteLength == 20 && caps.InputReportByteLength == 20)
                                            {
                                                result.Add(new HidEndpoint { Path = path, Pid = attrs.ProductID });
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(infoSet); }
            return result;
        }

        static bool WriteWithTimeout(SafeFileHandle handle, FileStream fs, byte[] data, int timeoutMs)
        {
            try
            {
                var ar = fs.BeginWrite(data, 0, data.Length, null, null);
                if (ar.CompletedSynchronously || ar.AsyncWaitHandle.WaitOne(timeoutMs))
                {
                    fs.EndWrite(ar);
                    return true;
                }
                CancelIoEx(handle, IntPtr.Zero);
                try { fs.EndWrite(ar); } catch { }
            }
            catch { }
            return false;
        }

        static byte[] ReadWithTimeout(SafeFileHandle handle, FileStream fs, int len, int timeoutMs)
        {
            byte[] buf = new byte[len];
            var ar = fs.BeginRead(buf, 0, len, null, null);
            if (ar.CompletedSynchronously || ar.AsyncWaitHandle.WaitOne(timeoutMs))
            {
                try
                {
                    int n = fs.EndRead(ar);
                    if (n > 0) return buf;
                }
                catch { }
                return null;
            }
            CancelIoEx(handle, IntPtr.Zero);
            try { fs.EndRead(ar); } catch { }
            return null;
        }

        static byte[] HidppQuery(SafeFileHandle hLong, FileStream fsLong, byte devIdx, byte featIdx, byte funcAndSwId, byte p0, byte p1, byte p2, int timeoutMs)
        {
            byte[] req = new byte[20];
            req[0] = 0x11;
            req[1] = devIdx;
            req[2] = featIdx;
            req[3] = funcAndSwId;
            req[4] = p0;
            req[5] = p1;
            req[6] = p2;
            if (!WriteWithTimeout(hLong, fsLong, req, timeoutMs))
                return null;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                int rem = Math.Max(40, timeoutMs - (int)sw.ElapsedMilliseconds);
                var r = ReadWithTimeout(hLong, fsLong, 20, rem);
                if (r == null) break;
                if (r[1] == devIdx)
                {
                    // Error frames (0xFF = HID++ 2.0 error, 0x8F = HID++ 1.0 error)
                    if (r[2] == 0xFF && r[3] == featIdx && r[4] == funcAndSwId) return r;
                    if (r[2] == 0x8F && r[3] == featIdx && r[4] == funcAndSwId) return r;
                    // Match both function ID (high nibble) and software ID (low nibble) to prevent cross-talk with Logi Options+/G HUB
                    if (r[2] == featIdx && r[3] == funcAndSwId)
                        return r;
                }
            }
            return null;
        }

        static DeviceKind MapLogitechType(byte logiType, string name)
        {
            switch (logiType)
            {
                case 0:
                case 2: return DeviceKind.Keyboard;
                case 3:
                case 4:
                case 5: return DeviceKind.Mouse;
                case 8: return DeviceKind.Headset;
                default: return DeviceKindHelper.InferFromName(name);
            }
        }

        static BatteryDevice QuerySlot(SafeFileHandle hLong, FileStream fsLong, ushort pid, byte dev)
        {
            var ping = HidppQuery(hLong, fsLong, dev, 0x00, 0x1A, 0x00, 0x00, 0x55, 500);
            if (ping == null || ping[2] == 0x8F || ping[2] == 0xFF) return null;

            string devName = Loc.T("logi_generic_name");
            DeviceKind kind = DeviceKind.Generic;

            // Feature 0x0005: DeviceName & DeviceType
            var fn = HidppQuery(hLong, fsLong, dev, 0x00, 0x0A, 0x00, 0x05, 0x00, 400);
            if (fn != null && fn[2] == 0x00 && fn[4] != 0)
            {
                var l = HidppQuery(hLong, fsLong, dev, fn[4], 0x0A, 0, 0, 0, 400);
                if (l != null && l[2] == fn[4])
                {
                    int nlen = l[4];
                    if (nlen > 0 && nlen <= 64)
                    {
                        var sb = new StringBuilder();
                        for (int off = 0; off < nlen; )
                        {
                            var c = HidppQuery(hLong, fsLong, dev, fn[4], 0x1A, (byte)off, 0, 0, 400);
                            if (c == null || c[2] != fn[4]) break;
                            int take = Math.Min(nlen - off, 16);
                            sb.Append(Encoding.UTF8.GetString(c, 4, take));
                            off += take;
                        }
                        string parsed = sb.ToString().TrimEnd('\0').Trim();
                        if (!string.IsNullOrEmpty(parsed)) devName = parsed;
                    }
                }
                var dt = HidppQuery(hLong, fsLong, dev, fn[4], 0x2A, 0, 0, 0, 400);
                if (dt != null && dt[2] == fn[4])
                    kind = MapLogitechType(dt[4], devName);
                else
                    kind = DeviceKindHelper.InferFromName(devName);
            }

            string id = string.Format("logi:{0:X4}:{1}", pid, dev);

            // Feature 0x1004: UnifiedBattery
            var fub = HidppQuery(hLong, fsLong, dev, 0x00, 0x0A, 0x10, 0x04, 0x00, 400);
            if (fub != null && fub[2] == 0x00 && fub[4] != 0)
            {
                var b = HidppQuery(hLong, fsLong, dev, fub[4], 0x1A, 0, 0, 0, 400);
                if (b != null && b[2] == fub[4])
                {
                    int pct = Math.Max(0, Math.Min(100, (int)b[4]));
                    byte status = b[6];
                    bool charging = (status == 1 || status == 2 || status == 3 || status == 4);
                    return new BatteryDevice
                    {
                        Id = id,
                        Name = devName,
                        Source = "Logitech HID++",
                        Kind = kind,
                        Percent = pct,
                        IsCharging = charging,
                        IsConnected = true,
                        LastUpdated = DateTime.Now,
                        State = status == 3 ? BatteryState.Full : (charging ? BatteryState.Charging : BatteryState.Discharging)
                    };
                }
            }

            // Feature 0x1000: BatteryStatus
            var fbs = HidppQuery(hLong, fsLong, dev, 0x00, 0x0A, 0x10, 0x00, 0x00, 400);
            if (fbs != null && fbs[2] == 0x00 && fbs[4] != 0)
            {
                var b = HidppQuery(hLong, fsLong, dev, fbs[4], 0x0A, 0, 0, 0, 400);
                if (b != null && b[2] == fbs[4])
                {
                    int pct = Math.Max(0, Math.Min(100, (int)b[4]));
                    byte status = b[6];
                    bool charging = (status == 1 || status == 2 || status == 3 || status == 4);
                    return new BatteryDevice
                    {
                        Id = id,
                        Name = devName,
                        Source = "Logitech HID++",
                        Kind = kind,
                        Percent = pct,
                        IsCharging = charging,
                        IsConnected = true,
                        LastUpdated = DateTime.Now,
                        State = charging ? BatteryState.Charging : BatteryState.Discharging
                    };
                }
            }

            return null;
        }

        public static List<BatteryDevice> ReadAll()
        {
            var devices = new List<BatteryDevice>();
            try
            {
                foreach (var ep in FindLogitechHidppEndpoints())
                {
                    using (var hLong = CreateFile(ep.Path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero))
                    {
                        if (hLong.IsInvalid) continue;
                        HidD_FlushQueue(hLong);
                        using (var fsLong = new FileStream(hLong, FileAccess.ReadWrite, 20, true))
                        {
                            bool foundOnSlots = false;
                            for (byte dev = 1; dev <= 6; dev++)
                            {
                                var r = QuerySlot(hLong, fsLong, ep.Pid, dev);
                                if (r != null)
                                {
                                    devices.Add(r);
                                    foundOnSlots = true;
                                }
                            }
                            if (!foundOnSlots)
                            {
                                var direct = QuerySlot(hLong, fsLong, ep.Pid, 0xFF);
                                if (direct != null) devices.Add(direct);
                            }
                        }
                    }
                }
            }
            catch { }
            return devices;
        }
    }

    // =========================================================================
    // Provider 3: Jabra USB / Link Dongle (optional, loads only from Program Files)
    // =========================================================================
    class JabraUsbProvider : IDisposable
    {
        const uint LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR = 0x00000100;
        const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x00000800;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryEx(string lpFileName, IntPtr hReservedNull, uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool FreeLibrary(IntPtr hModule);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void FirstScanDoneCb();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void DeviceAttachedCb(Jabra_DeviceInfo info);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void DeviceRemovedCb(ushort deviceID);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void RawHidCb(ushort deviceID, ushort usagePage, ushort usage, [MarshalAs(UnmanagedType.I1)] bool buttonInData);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void TranslatedHidCb(ushort deviceID, int translatedInData, [MarshalAs(UnmanagedType.I1)] bool buttonInData);

        [StructLayout(LayoutKind.Sequential)]
        struct Jabra_DeviceInfo
        {
            public ushort deviceID;
            public ushort productID;
            public ushort vendorID;
            public IntPtr deviceName;
            public IntPtr usbDevicePath;
            public IntPtr parentInstanceId;
            public int errStatus;
            [MarshalAs(UnmanagedType.I1)] public bool isBTPaired;
            public IntPtr dongleName;
            public IntPtr variant;
            public IntPtr serialNumber;
            [MarshalAs(UnmanagedType.I1)] public bool isInFirmwareUpdateMode;
            public int deviceconnection;
            public uint connectionId;
            public ushort parentDeviceId;
        }

        [DllImport("libjabra.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern void Jabra_SetAppID([MarshalAs(UnmanagedType.LPStr)] string inAppID);

        [DllImport("libjabra.dll", CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        static extern bool Jabra_InitializeV2(
            FirstScanDoneCb firstScanDone,
            DeviceAttachedCb deviceAttached,
            DeviceRemovedCb deviceRemoved,
            RawHidCb rawHid,
            TranslatedHidCb translatedHid,
            [MarshalAs(UnmanagedType.I1)] bool nonJabraDeviceDectection,
            IntPtr configParams);

        [DllImport("libjabra.dll", CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        static extern bool Jabra_Uninitialize();

        [DllImport("libjabra.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int Jabra_GetBatteryStatus(ushort deviceID, out int levelInPercent, [MarshalAs(UnmanagedType.I1)] out bool charging, [MarshalAs(UnmanagedType.I1)] out bool batteryLow);

        class JabraEntry { public ushort Pid; public string Name; }

        readonly object _lock = new object();
        readonly object _lifecycleLock = new object();
        readonly Dictionary<ushort, JabraEntry> _devices = new Dictionary<ushort, JabraEntry>();
        FirstScanDoneCb _cbScan;
        DeviceAttachedCb _cbAtt;
        DeviceRemovedCb _cbRem;
        RawHidCb _cbRaw;
        TranslatedHidCb _cbTr;
        IntPtr _dllHandle = IntPtr.Zero;
        volatile bool _initialized;
        volatile bool _disposed;

        public event Action DevicesChanged;

        static string PtrToStringUtf8(IntPtr ptr)
        {
            if (ptr == IntPtr.Zero) return null;
            int len = 0;
            while (Marshal.ReadByte(ptr, len) != 0 && len < 512) len++;
            if (len == 0) return "";
            byte[] buf = new byte[len];
            Marshal.Copy(ptr, buf, 0, len);
            return Encoding.UTF8.GetString(buf);
        }

        public bool Initialize()
        {
            lock (_lifecycleLock)
            {
                if (_disposed || _initialized) return _initialized;
                try
                {
                    // Security: load libjabra.dll ONLY from trusted Program Files Jabra Direct directories
                    // (never from the current/Downloads directory to prevent DLL hijacking).
                    string pf64 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                    string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                    string relPath = @"Jabra\Direct6\resources\app.asar.unpacked\node_modules\@gnaudio\jabra-node-sdk\Release\libjabra.dll";

                    string[] candidateFiles = new[]
                    {
                        Path.Combine(pf64, relPath),
                        Path.Combine(pf86, relPath)
                    };

                    string dllPath = candidateFiles.FirstOrDefault(File.Exists);
                    if (dllPath == null) return false;

                    _dllHandle = LoadLibraryEx(dllPath, IntPtr.Zero, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
                    if (_dllHandle == IntPtr.Zero) return false;

                    Jabra_SetAppID("AkkuTrayApp");

                    _cbScan = () => RaiseChanged();
                    _cbAtt = (Jabra_DeviceInfo info) =>
                    {
                        if (_disposed) return;
                        string name = PtrToStringUtf8(info.deviceName);
                        if (string.IsNullOrWhiteSpace(name)) name = Loc.T("jabra_generic_name");
                        lock (_lock) { _devices[info.deviceID] = new JabraEntry { Pid = info.productID, Name = name }; }
                        RaiseChanged();
                    };
                    _cbRem = (ushort id) =>
                    {
                        if (_disposed) return;
                        lock (_lock) { _devices.Remove(id); }
                        RaiseChanged();
                    };
                    _cbRaw = (ushort id, ushort up, ushort u, bool b) => { };
                    _cbTr = (ushort id, int tr, bool b) => { };

                    _initialized = Jabra_InitializeV2(_cbScan, _cbAtt, _cbRem, _cbRaw, _cbTr, false, IntPtr.Zero);
                    return _initialized;
                }
                catch
                {
                    return false;
                }
            }
        }

        void RaiseChanged()
        {
            if (_disposed) return;
            var h = DevicesChanged;
            if (h != null) h();
        }

        public List<BatteryDevice> ReadAll()
        {
            var list = new List<BatteryDevice>();
            if (!_initialized || _disposed) return list;

            KeyValuePair<ushort, JabraEntry>[] snapshot;
            lock (_lock) { snapshot = _devices.ToArray(); }

            foreach (var kv in snapshot)
            {
                if (_disposed) break;
                try
                {
                    int level;
                    bool charging;
                    bool low;
                    int rc = Jabra_GetBatteryStatus(kv.Key, out level, out charging, out low);
                    if (rc == 0 && level >= 0 && level <= 100)
                    {
                        string name = string.IsNullOrWhiteSpace(kv.Value.Name) ? Loc.T("jabra_generic_name") : kv.Value.Name;
                        list.Add(new BatteryDevice
                        {
                            Id = string.Format("jabra:{0:X4}", kv.Value.Pid),
                            Name = name,
                            Source = "Jabra USB",
                            Kind = DeviceKind.Headset,
                            Percent = level,
                            IsCharging = charging,
                            IsConnected = true,
                            LastUpdated = DateTime.Now,
                            State = charging ? (level >= 100 ? BatteryState.Full : BatteryState.Charging) : (low ? BatteryState.Low : BatteryState.Discharging)
                        });
                    }
                }
                catch { }
            }
            return list;
        }

        public void Dispose()
        {
            lock (_lifecycleLock)
            {
                if (_disposed) return;
                _disposed = true;
                if (_initialized)
                {
                    _initialized = false;
                    try { Jabra_Uninitialize(); } catch { }
                }
                if (_dllHandle != IntPtr.Zero)
                {
                    try { FreeLibrary(_dllHandle); } catch { }
                    _dllHandle = IntPtr.Zero;
                }
            }
        }
    }

    // =========================================================================
    // Dynamic Tray Icon Renderer
    // =========================================================================
    static class IconRenderer
    {
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool DestroyIcon(IntPtr hIcon);

        public static void ApplyFallbackIcon(NotifyIcon trayIcon)
        {
            ApplyIcon(trayIcon, DeviceKind.Generic, -1, false, true, 20);
        }

        public static void ApplyIcon(NotifyIcon trayIcon, DeviceKind kind, int pct, bool charging, bool stale, int lowThreshold)
        {
            Color accent;
            if (pct < 0)
                accent = Color.FromArgb(148, 163, 184); // Slate gray
            else if (charging)
                accent = Color.FromArgb(56, 189, 248);  // Sky blue
            else if (pct <= lowThreshold)
                accent = Color.FromArgb(239, 68, 68);   // Red
            else if (pct <= Math.Max(45, lowThreshold + 15))
                accent = Color.FromArgb(245, 158, 11);  // Amber
            else
                accent = Color.FromArgb(34, 197, 94);   // Green

            if (stale && pct >= 0)
                accent = Color.FromArgb(148, 163, 184);

            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                using (var bgBrush = new SolidBrush(Color.FromArgb(228, 24, 24, 27)))
                using (var borderPen = new Pen(Color.FromArgb(stale ? 110 : 215, accent), 1.6f))
                using (var path = RoundedRect(new RectangleF(1, 1, 30, 30), 6))
                {
                    g.FillPath(bgBrush, path);
                    g.DrawPath(borderPen, path);
                }

                // Top device glyph
                using (var pen = new Pen(Color.FromArgb(220, 226, 232, 240), 1.4f))
                using (var brush = new SolidBrush(Color.FromArgb(220, 226, 232, 240)))
                {
                    switch (kind)
                    {
                        case DeviceKind.Mouse:
                            g.DrawEllipse(pen, 12.5f, 2.5f, 7f, 6.5f);
                            g.DrawLine(pen, 16f, 2.5f, 16f, 5.2f);
                            break;
                        case DeviceKind.Headset:
                            g.DrawArc(pen, 11f, 2.8f, 10f, 8f, 180, 180);
                            g.FillRectangle(brush, 10.2f, 5.8f, 2.2f, 3.5f);
                            g.FillRectangle(brush, 19.6f, 5.8f, 2.2f, 3.5f);
                            break;
                        case DeviceKind.Keyboard:
                            g.DrawRectangle(pen, 9.5f, 3.2f, 13f, 5.5f);
                            g.DrawLine(pen, 11.5f, 5.5f, 20.5f, 5.5f);
                            g.DrawLine(pen, 12.5f, 7.2f, 19.5f, 7.2f);
                            break;
                        case DeviceKind.Gamepad:
                            g.DrawRectangle(pen, 10f, 3.5f, 12f, 5f);
                            g.FillEllipse(brush, 11.5f, 4.8f, 2f, 2f);
                            g.FillEllipse(brush, 18.5f, 4.8f, 2f, 2f);
                            break;
                        default:
                            g.DrawRectangle(pen, 10.5f, 3.2f, 10f, 5.2f);
                            g.FillRectangle(brush, 21f, 4.6f, 1.6f, 2.5f);
                            break;
                    }
                }

                // Percentage text
                string text = pct < 0 ? "--" : pct.ToString();
                float fontSize = text.Length >= 3 ? 9.5f : 12.0f;
                using (var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Point))
                using (var textBrush = new SolidBrush(stale && pct >= 0 ? Color.FromArgb(180, 203, 213, 225) : Color.White))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString(text, font, textBrush, new RectangleF(0, 8.5f, 32, 16), sf);
                }

                // Charging bolt
                if (charging)
                {
                    PointF[] bolt = new[]
                    {
                        new PointF(26.5f, 2.5f),
                        new PointF(23.5f, 6.5f),
                        new PointF(25.8f, 6.5f),
                        new PointF(24.0f, 10.5f),
                        new PointF(28.0f, 5.5f),
                        new PointF(25.7f, 5.5f)
                    };
                    using (var boltBrush = new SolidBrush(Color.FromArgb(56, 189, 248)))
                        g.FillPolygon(boltBrush, bolt);
                }

                // Bottom bar
                float barX = 4.5f, barY = 25.0f, barW = 23.0f, barH = 3.5f;
                using (var trackBrush = new SolidBrush(Color.FromArgb(70, 255, 255, 255)))
                    g.FillRectangle(trackBrush, barX, barY, barW, barH);

                if (pct > 0)
                {
                    float fillW = Math.Max(2f, barW * (pct / 100f));
                    using (var fillBrush = new SolidBrush(accent))
                        g.FillRectangle(fillBrush, barX, barY, fillW, barH);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    Icon oldIcon = trayIcon.Icon;
                    using (var tmpIcon = Icon.FromHandle(hIcon))
                    {
                        trayIcon.Icon = (Icon)tmpIcon.Clone();
                    }
                    if (oldIcon != null) oldIcon.Dispose();
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        static GraphicsPath RoundedRect(RectangleF bounds, float radius)
        {
            float d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    // =========================================================================
    // Settings Dialog (Device selection + language + general options)
    // =========================================================================
    class SettingsForm : Form
    {
        readonly TrayAppContext _app;
        readonly Label _lblHeader;
        readonly ListView _deviceList;
        readonly Button _btnRefresh;
        readonly Button _btnForgetOffline;
        readonly CheckBox _chkAutostart;
        readonly CheckBox _chkLowWarn;
        readonly NumericUpDown _numThreshold;
        readonly Label _lblInt;
        readonly NumericUpDown _numInterval;
        readonly Label _lblSec;
        readonly Label _lblLang;
        readonly ComboBox _cmbLang;
        readonly Button _btnClose;
        bool _populating;
        bool _scanning;

        public SettingsForm(TrayAppContext app)
        {
            _app = app;
            Size = new Size(560, 480);
            MinimumSize = new Size(500, 420);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false;
            Font = new Font("Segoe UI", 9.5f);

            _lblHeader = new Label
            {
                AutoSize = true,
                Location = new Point(14, 12),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };

            _deviceList = new ListView
            {
                Location = new Point(14, 38),
                Size = new Size(516, 200),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                GridLines = true
            };
            _deviceList.Columns.Add("", 215);
            _deviceList.Columns.Add("", 125);
            _deviceList.Columns.Add("", 155);
            _deviceList.ItemChecked += OnDeviceChecked;

            _btnRefresh = new Button
            {
                Location = new Point(14, 246),
                Size = new Size(140, 28),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            _btnRefresh.Click += (s, e) =>
            {
                _scanning = true;
                _btnRefresh.Enabled = false;
                _btnRefresh.Text = Loc.T("btn_scanning");
                _app.TriggerPoll(() =>
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            if (IsDisposed) return;
                            _scanning = false;
                            RefreshDeviceList();
                            _btnRefresh.Text = Loc.T("btn_scan");
                            _btnRefresh.Enabled = true;
                        }));
                    }
                    catch (ObjectDisposedException) { }
                    catch (InvalidOperationException) { }
                });
            };

            _btnForgetOffline = new Button
            {
                Location = new Point(162, 246),
                Size = new Size(185, 28),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            _btnForgetOffline.Click += (s, e) =>
            {
                _app.ForgetOfflineDevices();
                RefreshDeviceList();
            };

            _chkAutostart = new CheckBox
            {
                AutoSize = true,
                Location = new Point(14, 288),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
                Checked = _app.IsAutostartEnabled()
            };
            _chkAutostart.CheckedChanged += (s, e) =>
            {
                if (_populating) return;
                _app.SetAutostart(_chkAutostart.Checked);
            };

            _chkLowWarn = new CheckBox
            {
                AutoSize = true,
                Location = new Point(14, 318),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
                Checked = _app.Config.LowBatteryWarning
            };
            _numThreshold = new NumericUpDown
            {
                Location = new Point(265, 316),
                Size = new Size(55, 24),
                Minimum = 5,
                Maximum = 50,
                Value = _app.Config.LowBatteryThreshold,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            var lblPct = new Label
            {
                Text = "%",
                AutoSize = true,
                Location = new Point(324, 319),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };

            _lblInt = new Label
            {
                AutoSize = true,
                Location = new Point(14, 349),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            _numInterval = new NumericUpDown
            {
                Location = new Point(265, 346),
                Size = new Size(55, 24),
                Minimum = 10,
                Maximum = 600,
                Value = _app.Config.PollIntervalSeconds,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            _lblSec = new Label
            {
                AutoSize = true,
                Location = new Point(324, 349),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };

            _lblLang = new Label
            {
                AutoSize = true,
                Location = new Point(14, 381),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            _cmbLang = new ComboBox
            {
                Location = new Point(185, 378),
                Size = new Size(195, 24),
                DropDownStyle = ComboBoxStyle.DropDownList,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            _cmbLang.SelectedIndexChanged += OnLanguageChanged;

            _btnClose = new Button
            {
                Location = new Point(430, 395),
                Size = new Size(100, 30),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                DialogResult = DialogResult.OK
            };
            _btnClose.Click += (s, e) => Close();

            _chkLowWarn.CheckedChanged += (s, e) => SaveGeneralOptions();
            _numThreshold.ValueChanged += (s, e) => SaveGeneralOptions();
            _numInterval.ValueChanged += (s, e) => SaveGeneralOptions();

            Controls.AddRange(new Control[]
            {
                _lblHeader, _deviceList, _btnRefresh, _btnForgetOffline,
                _chkAutostart, _chkLowWarn, _numThreshold, lblPct,
                _lblInt, _numInterval, _lblSec,
                _lblLang, _cmbLang, _btnClose
            });

            ApplyLocalization();
            RefreshDeviceList();
        }

        void ApplyLocalization()
        {
            _populating = true;
            try
            {
                Text = Loc.T("settings_title");
                _lblHeader.Text = Loc.T("settings_header");
                _deviceList.Columns[0].Text = Loc.T("col_device");
                _deviceList.Columns[1].Text = Loc.T("col_source");
                _deviceList.Columns[2].Text = Loc.T("col_status");
                _btnRefresh.Text = _scanning ? Loc.T("btn_scanning") : Loc.T("btn_scan");
                _btnForgetOffline.Text = Loc.T("btn_forget_offline");
                _chkAutostart.Text = Loc.T("chk_autostart");
                _chkLowWarn.Text = Loc.T("chk_low_warn");
                _lblInt.Text = Loc.T("lbl_interval");
                _lblSec.Text = Loc.T("lbl_seconds");
                _lblLang.Text = Loc.T("lbl_language");
                _btnClose.Text = Loc.T("btn_close");

                _cmbLang.Items.Clear();
                _cmbLang.Items.Add(Loc.T("lang_auto"));
                _cmbLang.Items.Add("Deutsch");
                _cmbLang.Items.Add("English");

                string cur = _app.Config.Language;
                _cmbLang.SelectedIndex = cur == "de" ? 1 : (cur == "en" ? 2 : 0);
            }
            finally
            {
                _populating = false;
            }
        }

        void OnLanguageChanged(object sender, EventArgs e)
        {
            if (_populating) return;
            string lang = _cmbLang.SelectedIndex == 1 ? "de" : (_cmbLang.SelectedIndex == 2 ? "en" : "auto");
            if (lang == _app.Config.Language) return;

            _app.SetLanguage(lang);
            ApplyLocalization();
            RefreshDeviceList();
        }

        void SaveGeneralOptions()
        {
            if (_populating) return;
            _app.Config.LowBatteryWarning = _chkLowWarn.Checked;
            _app.Config.LowBatteryThreshold = (int)_numThreshold.Value;
            _app.Config.PollIntervalSeconds = (int)_numInterval.Value;
            _app.Config.Save();
            _app.ApplyTimerInterval();
            _app.RefreshIcons();
        }

        public void RefreshDeviceList()
        {
            _populating = true;
            try
            {
                _deviceList.Items.Clear();
                foreach (var dev in _app.GetAllKnownDevicesSnapshot())
                {
                    string status;
                    if (dev.IsConnected && dev.Percent >= 0)
                        status = string.Format("{0}% ({1})", dev.Percent, Loc.FormatState(dev.State));
                    else if (dev.Percent >= 0)
                        status = string.Format("{0}% ({1}, {2:HH:mm})", dev.Percent, Loc.T("status_offline"), dev.LastUpdated);
                    else
                        status = Loc.T("status_offline_standby");

                    var item = new ListViewItem(dev.Name ?? dev.Id);
                    item.SubItems.Add(dev.Source ?? "");
                    item.SubItems.Add(status);
                    item.Tag = dev.Id;
                    item.Checked = !_app.Config.HiddenDeviceIds.Contains(dev.Id);
                    _deviceList.Items.Add(item);
                }
            }
            finally
            {
                _populating = false;
            }
        }

        void OnDeviceChecked(object sender, ItemCheckedEventArgs e)
        {
            if (_populating) return;
            string id = e.Item.Tag as string;
            if (string.IsNullOrEmpty(id)) return;
            _app.SetDeviceVisible(id, e.Item.Checked);
        }
    }

    // =========================================================================
    // Main Tray Application Context
    // =========================================================================
    class TrayAppContext : ApplicationContext
    {
        const string AutostartRegKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        const string AutostartValueName = "AkkuTray";

        public readonly AppConfig Config;
        readonly Control _invoker;
        readonly ContextMenuStrip _menu;
        readonly System.Windows.Forms.Timer _pollTimer;
        readonly JabraUsbProvider _jabra;
        readonly object _pollCallbackLock = new object();
        readonly List<Action> _pendingCallbacks = new List<Action>();

        readonly Dictionary<string, BatteryDevice> _liveDevices = new Dictionary<string, BatteryDevice>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, BatteryDevice> _lastKnown = new Dictionary<string, BatteryDevice>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, NotifyIcon> _trayIcons = new Dictionary<string, NotifyIcon>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _warnedDevices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        NotifyIcon _fallbackIcon;
        SettingsForm _settingsForm;
        int _pollingFlag;
        volatile bool _exiting;

        public TrayAppContext()
        {
            // Dedicated hidden WinForms control guarantees a valid HWND for cross-thread BeginInvoke
            _invoker = new Control();
            var _ = _invoker.Handle;

            // Only update the AppData copy if the user has already opted into Autostart
            SyncInstalledCopyIfAutostartActive();

            Config = AppConfig.Load();
            Loc.LanguageSetting = Config.Language;

            foreach (var kv in Config.KnownDeviceNames)
            {
                _lastKnown[kv.Key] = new BatteryDevice
                {
                    Id = kv.Key,
                    Name = kv.Value,
                    Source = Config.KnownDeviceSources.ContainsKey(kv.Key) ? Config.KnownDeviceSources[kv.Key] : "",
                    Kind = Config.KnownDeviceKinds.ContainsKey(kv.Key) ? Config.KnownDeviceKinds[kv.Key] : DeviceKind.Generic,
                    Percent = -1,
                    IsConnected = false
                };
            }

            _menu = new ContextMenuStrip();
            _menu.Opening += (s, e) => RebuildContextMenu();

            EnsureFallbackIcon(true);

            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            _jabra = new JabraUsbProvider();
            _jabra.DevicesChanged += () => TriggerPoll();
            ThreadPool.QueueUserWorkItem(__ =>
            {
                if (_exiting) return;
                if (_jabra.Initialize() && !_exiting)
                {
                    Thread.Sleep(1200);
                    if (!_exiting) TriggerPoll();
                }
            });

            _pollTimer = new System.Windows.Forms.Timer { Interval = Config.PollIntervalSeconds * 1000 };
            _pollTimer.Tick += (s, e) => TriggerPoll();
            _pollTimer.Start();

            TriggerPoll();
        }

        void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume && !_exiting)
            {
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    Thread.Sleep(2500);
                    if (!_exiting) TriggerPoll();
                });
            }
        }

        void PostToUi(Action action)
        {
            if (_exiting || _invoker.IsDisposed || !_invoker.IsHandleCreated) return;
            try
            {
                _invoker.BeginInvoke(action);
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        public void SetLanguage(string lang)
        {
            Config.Language = lang;
            Loc.LanguageSetting = lang;
            Config.Save();
            SyncTrayIcons();
        }

        public void ApplyTimerInterval()
        {
            _pollTimer.Interval = Math.Max(10, Config.PollIntervalSeconds) * 1000;
        }

        public void RefreshIcons()
        {
            SyncTrayIcons();
        }

        public void TriggerPoll(Action onComplete = null)
        {
            if (_exiting) return;

            if (onComplete != null)
            {
                lock (_pollCallbackLock) { _pendingCallbacks.Add(onComplete); }
            }

            if (Interlocked.CompareExchange(ref _pollingFlag, 1, 0) != 0)
                return;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (_exiting) return;
                    var found = new List<BatteryDevice>();
                    var jabraDevs = _jabra.ReadAll();
                    var logiDevs = LogitechHidppProvider.ReadAll();
                    var btDevs = BluetoothBatteryProvider.ReadAll();

                    found.AddRange(jabraDevs);
                    found.AddRange(logiDevs);

                    var existingNames = new HashSet<string>(
                        found.Select(d => NormalizeName(d.Name)),
                        StringComparer.OrdinalIgnoreCase);

                    foreach (var bt in btDevs)
                    {
                        if (!existingNames.Contains(NormalizeName(bt.Name)))
                            found.Add(bt);
                    }

                    PostToUi(() =>
                    {
                        if (!_exiting) UpdateDevices(found);
                        FlushPendingCallbacks();
                    });
                }
                catch
                {
                    PostToUi(FlushPendingCallbacks);
                }
                finally
                {
                    Interlocked.Exchange(ref _pollingFlag, 0);
                }
            });
        }

        void FlushPendingCallbacks()
        {
            Action[] callbacks;
            lock (_pollCallbackLock)
            {
                if (_pendingCallbacks.Count == 0) return;
                callbacks = _pendingCallbacks.ToArray();
                _pendingCallbacks.Clear();
            }
            foreach (var cb in callbacks)
            {
                try { cb(); } catch { }
            }
        }

        static string NormalizeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            return Regex.Replace(name.ToLowerInvariant(), @"[^a-z0-9]", "");
        }

        void UpdateDevices(List<BatteryDevice> found)
        {
            _liveDevices.Clear();
            bool configChanged = false;

            foreach (var d in found)
            {
                _liveDevices[d.Id] = d;
                _lastKnown[d.Id] = d;

                if (!Config.KnownDeviceNames.ContainsKey(d.Id) || Config.KnownDeviceNames[d.Id] != d.Name)
                {
                    Config.KnownDeviceNames[d.Id] = d.Name;
                    Config.KnownDeviceSources[d.Id] = d.Source;
                    Config.KnownDeviceKinds[d.Id] = d.Kind;
                    configChanged = true;
                }
            }

            foreach (var kv in _lastKnown)
            {
                if (!_liveDevices.ContainsKey(kv.Key))
                    kv.Value.IsConnected = false;
            }

            if (configChanged) Config.Save();

            SyncTrayIcons();

            if (_settingsForm != null && !_settingsForm.IsDisposed)
                _settingsForm.RefreshDeviceList();
        }

        static void DisposeNotifyIcon(NotifyIcon ni)
        {
            if (ni == null) return;
            ni.Visible = false;
            Icon oldIcon = ni.Icon;
            ni.Icon = null;
            if (oldIcon != null) oldIcon.Dispose();
            ni.Dispose();
        }

        void SyncTrayIcons()
        {
            var activeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in _lastKnown)
            {
                if (Config.HiddenDeviceIds.Contains(kv.Key)) continue;
                if (kv.Value.IsConnected || kv.Value.Percent >= 0)
                    activeIds.Add(kv.Key);
            }

            var toRemove = _trayIcons.Keys.Where(id => !activeIds.Contains(id)).ToList();
            foreach (var id in toRemove)
            {
                DisposeNotifyIcon(_trayIcons[id]);
                _trayIcons.Remove(id);
            }

            foreach (var id in activeIds.OrderBy(x => x))
            {
                NotifyIcon ni;
                if (!_trayIcons.TryGetValue(id, out ni))
                {
                    ni = new NotifyIcon
                    {
                        Visible = true,
                        ContextMenuStrip = _menu
                    };
                    ni.DoubleClick += (s, e) => OpenSettings();
                    _trayIcons[id] = ni;
                }

                BatteryDevice live;
                _liveDevices.TryGetValue(id, out live);
                BatteryDevice last = _lastKnown[id];

                int pct = live != null ? live.Percent : last.Percent;
                bool charging = live != null && live.IsCharging;
                bool stale = (live == null);

                IconRenderer.ApplyIcon(ni, last.Kind, pct, charging, stale, Config.LowBatteryThreshold);

                string tooltip;
                if (live != null)
                {
                    tooltip = string.Format("{0}: {1}% ({2})", live.Name, live.Percent, Loc.FormatState(live.State));
                    if (Config.LowBatteryWarning && !live.IsCharging && live.Percent <= Config.LowBatteryThreshold && !_warnedDevices.Contains(id))
                    {
                        _warnedDevices.Add(id);
                        ni.ShowBalloonTip(5000, Loc.T("warn_low_title") + live.Name, tooltip, ToolTipIcon.Warning);
                    }
                    else if (live.Percent > Config.LowBatteryThreshold + 5 || live.IsCharging)
                    {
                        _warnedDevices.Remove(id);
                    }
                }
                else
                {
                    tooltip = string.Format("{0}: {1}% ({2} {3:HH:mm})", last.Name, last.Percent, Loc.T("status_last_seen"), last.LastUpdated);
                }
                ni.Text = TruncateTooltip(tooltip);
            }

            EnsureFallbackIcon(_trayIcons.Count == 0);
        }

        void EnsureFallbackIcon(bool visible)
        {
            if (visible)
            {
                if (_fallbackIcon == null)
                {
                    _fallbackIcon = new NotifyIcon
                    {
                        Visible = true,
                        ContextMenuStrip = _menu,
                        Text = TruncateTooltip(Loc.T("fallback_tooltip"))
                    };
                    _fallbackIcon.DoubleClick += (s, e) => OpenSettings();
                    IconRenderer.ApplyFallbackIcon(_fallbackIcon);
                }
                else
                {
                    _fallbackIcon.Text = TruncateTooltip(Loc.T("fallback_tooltip"));
                    _fallbackIcon.Visible = true;
                }
            }
            else if (_fallbackIcon != null)
            {
                _fallbackIcon.Visible = false;
            }
        }

        void RebuildContextMenu()
        {
            var oldItems = new ToolStripItem[_menu.Items.Count];
            _menu.Items.CopyTo(oldItems, 0);
            _menu.Items.Clear();
            foreach (var old in oldItems) old.Dispose();

            var devices = GetAllKnownDevicesSnapshot();
            if (devices.Count == 0)
            {
                _menu.Items.Add(new ToolStripMenuItem(Loc.T("menu_no_devices")) { Enabled = false });
            }
            else
            {
                foreach (var d in devices)
                {
                    bool visible = !Config.HiddenDeviceIds.Contains(d.Id);
                    string state = (d.IsConnected && d.Percent >= 0)
                        ? string.Format("{0}% ({1})", d.Percent, Loc.FormatState(d.State))
                        : (d.Percent >= 0 ? string.Format("{0}% ({1})", d.Percent, Loc.T("status_offline")) : Loc.T("status_offline"));

                    var item = new ToolStripMenuItem(string.Format("{0}: {1}", d.Name, state))
                    {
                        Checked = visible
                    };
                    string devId = d.Id;
                    item.Click += (s, e) => SetDeviceVisible(devId, !visible);
                    _menu.Items.Add(item);
                }
            }

            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(new ToolStripMenuItem(Loc.T("menu_settings"), null, (s, e) => OpenSettings()));
            _menu.Items.Add(new ToolStripMenuItem(Loc.T("menu_refresh"), null, (s, e) => TriggerPoll()));
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(new ToolStripMenuItem(Loc.T("menu_exit"), null, (s, e) => ExitApp()));
        }

        public List<BatteryDevice> GetAllKnownDevicesSnapshot()
        {
            return _lastKnown.Values
                .OrderByDescending(d => d.IsConnected)
                .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public void SetDeviceVisible(string id, bool visible)
        {
            if (visible)
                Config.HiddenDeviceIds.Remove(id);
            else
                Config.HiddenDeviceIds.Add(id);

            Config.Save();
            SyncTrayIcons();
        }

        public void ForgetOfflineDevices()
        {
            var offlineIds = _lastKnown.Keys.Where(id => !_liveDevices.ContainsKey(id)).ToList();
            foreach (var id in offlineIds)
            {
                _lastKnown.Remove(id);
                Config.KnownDeviceNames.Remove(id);
                Config.KnownDeviceSources.Remove(id);
                Config.KnownDeviceKinds.Remove(id);
                Config.HiddenDeviceIds.Remove(id);
            }
            Config.Save();
            SyncTrayIcons();
        }

        public void OpenSettings()
        {
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.RefreshDeviceList();
                _settingsForm.BringToFront();
                _settingsForm.Activate();
                return;
            }
            _settingsForm = new SettingsForm(this);
            _settingsForm.Show();
        }

        static string TruncateTooltip(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= 63 ? s : s.Substring(0, 60) + "...";
        }

        static void SyncInstalledCopyIfAutostartActive()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(AutostartRegKey, true))
                {
                    if (key == null) return;
                    string existing = key.GetValue(AutostartValueName) as string;
                    if (string.IsNullOrWhiteSpace(existing)) return;

                    string targetExe = AppConfig.GetInstalledExePath();
                    string targetDir = Path.GetDirectoryName(targetExe);
                    if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);

                    string currentExe = Application.ExecutablePath;
                    if (!string.Equals(Path.GetFullPath(currentExe), Path.GetFullPath(targetExe), StringComparison.OrdinalIgnoreCase))
                    {
                        File.Copy(currentExe, targetExe, true);
                    }
                    key.SetValue(AutostartValueName, "\"" + targetExe + "\"");
                }
            }
            catch { }
        }

        public bool IsAutostartEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(AutostartRegKey, false))
                {
                    if (key == null) return false;
                    string val = key.GetValue(AutostartValueName) as string;
                    if (string.IsNullOrWhiteSpace(val)) return false;
                    return File.Exists(val.Trim().Trim('"'));
                }
            }
            catch { return false; }
        }

        public void SetAutostart(bool enable)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(AutostartRegKey, true))
                {
                    if (key == null) return;
                    if (!enable)
                    {
                        key.DeleteValue(AutostartValueName, false);
                    }
                    else
                    {
                        string targetExe = AppConfig.GetInstalledExePath();
                        string targetDir = Path.GetDirectoryName(targetExe);
                        if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);

                        string currentExe = Application.ExecutablePath;
                        if (!string.Equals(Path.GetFullPath(currentExe), Path.GetFullPath(targetExe), StringComparison.OrdinalIgnoreCase))
                            File.Copy(currentExe, targetExe, true);

                        key.SetValue(AutostartValueName, "\"" + targetExe + "\"");
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(Loc.T("err_autostart") + ex.Message, "AkkuTray", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        void ExitApp()
        {
            _exiting = true;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _pollTimer.Stop();
            _pollTimer.Dispose();

            if (_settingsForm != null && !_settingsForm.IsDisposed)
                _settingsForm.Close();

            foreach (var ni in _trayIcons.Values)
                DisposeNotifyIcon(ni);
            _trayIcons.Clear();

            DisposeNotifyIcon(_fallbackIcon);
            _fallbackIcon = null;

            _menu.Dispose();
            _jabra.Dispose();
            _invoker.Dispose();
            Application.Exit();
        }
    }

    static class Program
    {
        const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x00000800;

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetDefaultDllDirectories(uint DirectoryFlags);

        [STAThread]
        static void Main()
        {
            // Security: restrict default DLL search path for Win32 system DLLs to System32
            try { SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32); } catch { }

            string mutexName = "Local\\AkkuTray_" + Environment.UserName;
            bool createdNew;
            using (var mutex = new Mutex(true, mutexName, out createdNew))
            {
                if (!createdNew) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayAppContext());
            }
        }
    }
}
