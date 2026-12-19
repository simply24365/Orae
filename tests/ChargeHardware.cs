using System;

namespace Orae
{
    // Standalone, opt-in integration check only. Never linked into the portable application.
    // Uses both sides of the shipping transport, including a single Windows elevation prompt.
    internal static class ChargeHardware
    {
        static int Main(string[] args)
        {
            if (ChargeLink.IsSession(args)) return ChargeLink.Serve(args);
            if (args.Length!=1 || args[0]!="--verify-and-restore") return 2;
            using (var link=new ChargeLink()) {
                var before=link.Send(ChargeRequest.Read,true);
                Console.WriteLine("Initial: "+before);
                if (before!=ChargeState.Limited) return 3;
                var off=ChargeState.Disconnected;
                var on=ChargeState.Disconnected;
                var last=ChargeState.Disconnected;
                try {
                    off=link.Send(ChargeRequest.RemoveLimit,false);
                } finally {
                    on=link.Send(ChargeRequest.EnableLimit,false);
                    last=link.Send(ChargeRequest.Read,false);
                    Console.WriteLine("Off: {0}, restore: {1}, fresh read: {2}",off,on,last);
                }
                if (last!=ChargeState.Limited) return 4;
                return off==ChargeState.Full && on==ChargeState.Limited ? 0 : 5;
            }
        }
    }
}
