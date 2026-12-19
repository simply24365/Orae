using System;
namespace Orae
{
    static class Inspect
    {
        [STAThread] public static void Main()
        {
            var d = new WindowsDevice();
            var b = d.Status();
            Console.WriteLine("present={0} dc={1} percent={2} energy={3:F3}/{4:F3} W={5:F2}", b.Present, b.OnBattery, b.Percent, b.LeftWh, b.FullWh, b.RateW);
            Console.WriteLine("scheme={0} mode={1}", d.Plan, d.Mode);
            Console.WriteLine("brightness={0} usb={1} contrast={2} theme={3}/{4}", d.Brightness, WindowsDevice.UsbAttached(), d.HighContrast, d.Theme("AppsUseLightTheme"),d.Theme("SystemUsesLightTheme"));
            foreach (var setting in Policy.Settings)
                try { Console.WriteLine("{0}={1}",setting.Id,d.Read(d.Plan,setting)); }
                catch(Exception ex) { Console.WriteLine("ERROR: {0} ({1})", setting.Id, ex.Message); Environment.ExitCode=1; }
        }
    }
}
