using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Orae
{
    internal class Battery
    {
        public bool Known, OnBattery, Present, Draining;
        public int Percent = -1;
        public double FullWh, LeftWh, RateW;
        public bool HasEnergy { get { return FullWh > 0 && LeftWh >= 0 && LeftWh <= FullWh; } }
    }

    internal sealed class Setting
    {
        public readonly string Id, Label;
        public readonly Guid Group, Item;
        public readonly bool Overlay;
        public readonly uint Maximum;
        public Setting(string id, string label, string group, string item, uint maximum, bool overlay = false)
        {
            Id = id; Label = label; Group = new Guid(group); Item = new Guid(item);
            Maximum = maximum; Overlay = overlay;
        }
    }

    internal static class Policy
    {
        const string Processor = "54533251-82be-4824-96c1-47b60b740d00";
        const string Video = "7516b95f-f776-4464-8c53-06167f40cc99";
        const string Sleep = "238c9fa8-0aad-41ed-83f4-97be242c8f20";
        public static readonly Guid Efficiency = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a");
        public static readonly Guid Performance = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");
        public static readonly Setting[] Settings = {
            new Setting("lid", "덮개 동작", "4f971e89-eebd-4455-a8de-9e59040e7347", "5ca83367-6e45-459f-a27b-476b1d01c936", 3),
            new Setting("idle", "자동 절전 방지", Sleep, "29f6c1db-86da-48c5-9fdb-f2b67b1f44da", UInt32.MaxValue),
            new Setting("hibernate", "최대 절전 예약", Sleep, "9d7815a6-7ee4-497e-8888-515a05f02364", UInt32.MaxValue),
            new Setting("display", "화면 끄기", Video, "3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e", UInt32.MaxValue),
            new Setting("movie", "영상 전력 최적화", "9596fb26-9850-41fd-ac3e-f7c3c00afd4b", "34c7b99f-9a6d-4b3c-8dc7-b6693b78cef4", 2),
            new Setting("cpu0", "CPU 전력 효율", Processor, "36687f9e-e3a5-4dbf-b1dc-15eb381c6863", 100, true),
            new Setting("cpu1", "CPU 전력 효율 1", Processor, "36687f9e-e3a5-4dbf-b1dc-15eb381c6864", 100, true),
            new Setting("level", "배터리 화면 밝기", Video, "aded5e82-b909-4619-9949-f5d71dac0bcb", 100)
        };
        public static Setting Find(string id) { return Array.Find(Settings, delegate(Setting a){return a.Id == id;}); }
        public static bool IsMode(Guid value) { return value == Guid.Empty || value == Efficiency || value == Performance; }
        public static bool IsTheme(string id) { return id == "AppsUseLightTheme" || id == "SystemUsesLightTheme"; }
    }

    internal interface IDevice
    {
        Battery Status();
        Guid Plan { get; }
        Guid Mode { get; set; }
        uint Read(Guid plan, Setting setting);
        void Write(Guid plan, Setting setting, uint value);
        void Refresh(Guid plan);
        int Brightness { get; set; }
        int Theme(string id);
        void ChangeTheme(string id, int value);
        void NotifyTheme();
        bool HighContrast { get; }
    }

    internal sealed class WindowsDevice : IDevice
    {
        [StructLayout(LayoutKind.Sequential)]
        struct PowerStatus
        {
            public byte Line, Flags, Percent, Saver;
            public int LifeTime, FullLifeTime;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct SystemBattery
        {
            public byte Line, Present, Charging, Discharging;
            public uint Spare;
            public uint Maximum, Remaining;
            public int Rate;
            public uint Estimate, Alert1, Alert2;
        }
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out PowerStatus s);
        [DllImport("powrprof.dll")] static extern uint CallNtPowerInformation(int level, IntPtr input, uint inSize, out SystemBattery data, uint size);
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr plan);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid plan);
        [DllImport("powrprof.dll")] static extern uint PowerGetUserConfiguredDCPowerMode(out Guid mode);
        [DllImport("powrprof.dll")] static extern uint PowerSetUserConfiguredDCPowerMode(ref Guid mode);
        [DllImport("powrprof.dll")] static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid key, out uint value);
        [DllImport("powrprof.dll")] static extern uint PowerWriteDCValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid key, uint value);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);
        const string Personal = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        static void Check(uint result)
        {
            if (result != 0) throw new Win32Exception((int)result);
        }

        public Battery Status()
        {
            var result = new Battery();
            PowerStatus p;
            if (GetSystemPowerStatus(out p)) {
                result.Present = p.Flags != 255 && (p.Flags & 128) == 0;
                result.Known = p.Line <= 1;
                result.OnBattery = p.Line == 0;
                if (p.Percent <= 100) result.Percent = p.Percent;
            }
            SystemBattery b;
            if (CallNtPowerInformation(5, IntPtr.Zero, 0, out b, (uint)Marshal.SizeOf(typeof(SystemBattery))) == 0 && b.Present != 0) {
                result.Present = true;
                result.Draining = b.Discharging != 0 && b.Line == 0;
                if (!result.Known) { result.OnBattery = b.Line == 0; result.Known = true; }
                if (b.Maximum > 1000 && b.Maximum < 1000000 && b.Remaining <= b.Maximum) {
                    result.FullWh = b.Maximum / 1000.0;
                    result.LeftWh = b.Remaining / 1000.0;
                    if (result.Percent < 0) result.Percent = (int)Math.Round(100.0 * b.Remaining / b.Maximum);
                }
                if (result.Draining && Math.Abs((long)b.Rate) < 250000 && Math.Abs((long)b.Rate) > 50)
                    result.RateW = Math.Abs((double)b.Rate) / 1000.0;
            }
            return result;
        }

        public Guid Plan
        {
            get {
                IntPtr p;
                Check(PowerGetActiveScheme(IntPtr.Zero, out p));
                try { return (Guid)Marshal.PtrToStructure(p, typeof(Guid)); }
                finally { LocalFree(p); }
            }
        }

        public Guid Mode
        {
            get { Guid mode; Check(PowerGetUserConfiguredDCPowerMode(out mode)); return mode; }
            set { if (!Policy.IsMode(value)) throw new ArgumentException(); Check(PowerSetUserConfiguredDCPowerMode(ref value)); }
        }

        public uint Read(Guid plan, Setting setting)
        {
            uint v;
            Guid scheme = setting.Overlay ? Policy.Efficiency : plan, g = setting.Group, k = setting.Item;
            Check(PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref g, ref k, out v));
            return v;
        }
        public void Write(Guid plan, Setting setting, uint value)
        {
            if (value > setting.Maximum) throw new ArgumentOutOfRangeException();
            Guid scheme = setting.Overlay ? Policy.Efficiency : plan, g = setting.Group, k = setting.Item;
            Check(PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref g, ref k, value));
        }
        public void Refresh(Guid plan)
        {
            // Never select an old scheme over a new one chosen by the user.
            if (Plan == plan) Check(PowerSetActiveScheme(IntPtr.Zero, ref plan));
        }

        public int Brightness
        {
            get {
                using (var search = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=True"))
                using (var results = search.Get())
                    foreach (ManagementObject item in results) using (item) return Convert.ToInt32(item["CurrentBrightness"]);
                throw new InvalidOperationException("내장 화면의 밝기를 읽을 수 없습니다.");
            }
            set {
                if (value < 0 || value > 100) throw new ArgumentOutOfRangeException();
                using (var search = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=True"))
                using (var results = search.Get())
                    foreach (ManagementObject item in results) using (item) {
                        var s = Status();
                        if (!s.Known || !s.OnBattery) throw new InvalidOperationException("전원이 변경되었습니다.");
                        using (var args = item.GetMethodParameters("WmiSetBrightness")) {
                            args["Timeout"] = (uint)0;
                            args["Brightness"] = (byte)value;
                            using (var reply = item.InvokeMethod("WmiSetBrightness", args, null))
                                if (reply != null && reply["ReturnValue"] != null) Check(Convert.ToUInt32(reply["ReturnValue"]));
                        }
                        return;
                    }
                throw new InvalidOperationException("조절할 수 있는 내장 화면이 없습니다.");
            }
        }

        public bool HighContrast { get { return System.Windows.SystemParameters.HighContrast; } }
        public int Theme(string id)
        {
            if (!Policy.IsTheme(id)) throw new ArgumentException();
            using (var key = Registry.CurrentUser.OpenSubKey(Personal))
                return key == null ? -1 : Convert.ToInt32(key.GetValue(id, -1));
        }
        public void ChangeTheme(string id, int value)
        {
            if (!Policy.IsTheme(id) || value < -1 || value > 1) throw new ArgumentException();
            using (var key = Registry.CurrentUser.CreateSubKey(Personal)) {
                if (value == -1) key.DeleteValue(id, false);
                else key.SetValue(id, value, RegistryValueKind.DWord);
            }
        }
        public void NotifyTheme()
        {
            // Finish delivering the preference change before the last window exits.
            IntPtr unused;
            SendMessageTimeout(new IntPtr(0xffff), 0x001A, IntPtr.Zero, "ImmersiveColorSet", 0x0002, 100, out unused);
        }

        public static bool? UsbAttached()
        {
            try {
                using (var search = new ManagementObjectSearcher(@"root\cimv2", "SELECT InterfaceType FROM Win32_DiskDrive WHERE InterfaceType='USB'"))
                using (var results = search.Get()) return results.Count > 0;
            } catch { return null; }
        }
    }
}

