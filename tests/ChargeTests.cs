using System;

namespace Orae
{
    static class ChargeTests
    {
        sealed class Device : IChargeDevice
        {
            public ChargeState State=ChargeState.Limited;
            public int Reads, Writes;
            public bool Accept=true, Apply=true, FailRead, FailSet;
            public ChargeState Read()
            {
                Reads++;
                if (FailRead) throw new InvalidOperationException();
                return State;
            }
            public bool SetLimit(bool enabled)
            {
                Writes++;
                if (FailSet) throw new InvalidOperationException();
                if (Apply) State=enabled ? ChargeState.Limited : ChargeState.Full;
                return Accept;
            }
        }
        static int checks;
        static void Test(string label, bool value)
        {
            if (!value) throw new Exception(label);
            Console.WriteLine("ok  "+label);
            checks++;
        }
        static void Main()
        {
            var device=new Device();
            var zeros=new byte[2];
            byte[] enabled={1,0,0,0,0};
            Test("firmware 80", AcerChargeDevice.Decode((byte)3,zeros,enabled)==ChargeState.Limited);
            Test("firmware 100", AcerChargeDevice.Decode((byte)1,zeros,new byte[5])==ChargeState.Full);
            Test("no health bit", AcerChargeDevice.Decode((byte)2,zeros,enabled)==ChargeState.Unsupported);
            Test("calibration in progress", AcerChargeDevice.Decode((byte)3,zeros,new byte[]{1,2,0,0,0})==ChargeState.Calibrating);
            Test("bad status", AcerChargeDevice.Decode((byte)3,zeros,new byte[]{3,0,0,0,0})==ChargeState.Unreadable);
            Test("missing status", AcerChargeDevice.Decode((byte)3,zeros,null)==ChargeState.Unreadable);
            Test("bad response length", AcerChargeDevice.Decode((byte)3,new byte[1],enabled)==ChargeState.Unreadable);
            Test("device returned error", AcerChargeDevice.Decode((byte)3,new byte[]{0,1},enabled)==ChargeState.Unreadable);
            Test("read without write", ChargeControl.Run(device,ChargeRequest.Read)==ChargeState.Limited && device.Writes==0);
            device.State=ChargeState.Full;
            Test("external change observed", ChargeControl.Run(device,ChargeRequest.Read)==ChargeState.Full && device.Writes==0);
            Test("stale request already applied", ChargeControl.Run(device,ChargeRequest.RemoveLimit)==ChargeState.Full && device.Writes==0);
            int count=device.Reads;
            Test("enable once and verify", ChargeControl.Run(device,ChargeRequest.EnableLimit)==ChargeState.Limited &&
                device.Writes==1 && device.Reads==count+2);
            Test("disable once and verify", ChargeControl.Run(device,ChargeRequest.RemoveLimit)==ChargeState.Full && device.Writes==2);
            foreach (var unsafeState in new[]{ChargeState.Unsupported,ChargeState.Unreadable,ChargeState.Calibrating}) {
                device.State=unsafeState;
                Test("no write when "+unsafeState, ChargeControl.Run(device,ChargeRequest.EnableLimit)==unsafeState && device.Writes==2);
            }
            device.State=ChargeState.Full;
            Test("invalid instruction", ChargeControl.Run(device,(ChargeRequest)88)==ChargeState.Unreadable && device.Writes==2);
            device.Apply=false;
            Test("unchanged readback, no second write", ChargeControl.Run(device,ChargeRequest.EnableLimit)==ChargeState.Unconfirmed && device.Writes==3);
            device.Accept=false;
            Test("controller rejected", ChargeControl.Run(device,ChargeRequest.EnableLimit)==ChargeState.Unconfirmed && device.Writes==4);
            device.FailRead=true;
            Test("read failed", ChargeControl.Run(device,ChargeRequest.EnableLimit)==ChargeState.Unreadable && device.Writes==4);
            device.FailRead=false; device.FailSet=true;
            Test("write error", ChargeControl.Run(device,ChargeRequest.EnableLimit)==ChargeState.Unconfirmed && device.Writes==5);
            var link=new ChargeLink();
            Test("no automatic connection", link.Send(ChargeRequest.Read,false)==ChargeState.Lost);
            Test("no write before connecting", link.Send(ChargeRequest.EnableLimit,true)==ChargeState.Lost);
            link.Dispose();
            Test("closed link cannot connect", link.Send(ChargeRequest.Read,true)==ChargeState.Lost);
            Test("ignore invalid session", ChargeLink.Serve(new[]{"--charge-session","1","invalid"})==2);
            Console.WriteLine("{0} charge checks passed.",checks);
        }
    }
}
