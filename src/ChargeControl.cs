using System;
using System.Management;
using System.Threading;
using Microsoft.Win32;

namespace Orae
{
    internal enum ChargeRequest : byte { Read=1, EnableLimit=2, RemoveLimit=3 }
    internal enum ChargeState : byte
    {
        Disconnected, Limited, Full, Calibrating, Unsupported, Unreadable, Unconfirmed, Canceled, Lost
    }

    internal interface IChargeDevice
    {
        ChargeState Read();
        bool SetLimit(bool enabled);
    }

    // No saved preference, automatic reapplication or rollback. The device owns this state.
    internal static class ChargeControl
    {
        public static ChargeState Run(IChargeDevice device, ChargeRequest request)
        {
            bool attempted=false;
            try {
                var before=device.Read();
                if (request==ChargeRequest.Read) return before;
                if (request!=ChargeRequest.EnableLimit && request!=ChargeRequest.RemoveLimit)
                    return ChargeState.Unreadable;
                if (before!=ChargeState.Limited && before!=ChargeState.Full) return before;
                var target=request==ChargeRequest.EnableLimit ? ChargeState.Limited : ChargeState.Full;
                if (before==target) return before;
                attempted=true;
                bool accepted=device.SetLimit(target==ChargeState.Limited);
                var after=device.Read();
                // Allow a slow controller to catch up. Never repeat a write.
                if (accepted && after==before) { Thread.Sleep(350); after=device.Read(); }
                if (after==ChargeState.Calibrating) return after;
                return accepted && after==target ? after : ChargeState.Unconfirmed;
            } catch {
                return attempted ? ChargeState.Unconfirmed : ChargeState.Unreadable;
            }
        }
    }

    // Acer BatteryControl methods 20 and 21. Only the first battery and the health bit.
    // https://www.kernel.org/doc/html/latest/wmi/devices/acer-wmi-battery.html
    internal sealed class AcerChargeDevice : IChargeDevice, IDisposable
    {
        const byte BatteryNumber=1, HealthMode=1;
        static readonly Guid AcerInterface=new Guid("79772EC5-04B1-4bfd-843C-61E7F77B6CC9");
        ManagementObject battery;

        public static ChargeState Decode(object flags, byte[] result, byte[] status)
        {
            if (!(flags is byte) || result==null || result.Length!=2 || result[0]!=0 || result[1]!=0 ||
                status==null || status.Length!=5) return ChargeState.Unreadable;
            if (((byte)flags & HealthMode)==0) return ChargeState.Unsupported;
            if (status[1]!=0) return ChargeState.Calibrating;
            if (status[0]>1) return ChargeState.Unreadable;
            return status[0]==1 ? ChargeState.Limited : ChargeState.Full;
        }

        public bool Open()
        {
            var vendor=Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS",
                "SystemManufacturer",null) as string;
            if (!String.Equals(vendor,"Acer",StringComparison.OrdinalIgnoreCase)) return false;
            try {
                using (var type=new ManagementClass(@"root\WMI:BatteryControl")) {
                    type.Get();
                    Guid id;
                    if (!Guid.TryParse(type.Qualifiers["guid"].Value as string,out id) || id!=AcerInterface)
                        return false;
                    using (var list=type.GetInstances()) {
                        foreach (ManagementObject item in list) {
                            using (item) {
                                if (!Object.Equals(item["Active"],true)) continue;
                                if (battery!=null) return false;
                                battery=new ManagementObject(item.Path.Path);
                            }
                        }
                    }
                }
                return battery!=null;
            } catch (ManagementException e) {
                if (e.ErrorCode==ManagementStatus.InvalidClass || e.ErrorCode==ManagementStatus.NotFound)
                    return false;
                throw;
            }
        }

        public ChargeState Read()
        {
            const string method="GetBatteryHealthControlStatus";
            using (var args=battery.GetMethodParameters(method)) {
                args["uBatteryNo"]=BatteryNumber;
                args["uFunctionQuery"]=HealthMode;
                args["uReserved"]=new byte[2];
                using (var data=battery.InvokeMethod(method,args,null)) {
                    return Decode(data["uFunctionList"],data["uReturn"] as byte[],data["uFunctionStatus"] as byte[]);
                }
            }
        }

        public bool SetLimit(bool enabled)
        {
            const string method="SetBatteryHealthControl";
            using (var args=battery.GetMethodParameters(method)) {
                args["uBatteryNo"]=BatteryNumber;
                args["uFunctionMask"]=HealthMode;
                args["uFunctionStatus"]=(byte)(enabled ? 1 : 0);
                args["uReservedIn"]=new byte[5];
                using (var data=battery.InvokeMethod(method,args,null))
                    return Object.Equals(data["uReturn"],(ushort)0);
            }
        }

        public static ChargeState Execute(ChargeRequest request)
        {
            try {
                using (var device=new AcerChargeDevice()) {
                    if (!device.Open()) return ChargeState.Unsupported;
                    return ChargeControl.Run(device,request);
                }
            } catch { return ChargeState.Unreadable; }
        }
        public void Dispose() { if (battery!=null) battery.Dispose(); }
    }
}
