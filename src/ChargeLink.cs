using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Orae
{
    // One private session for this app instance. The elevated side has no UI or general command API.
    internal sealed class ChargeLink : IDisposable
    {
        const string Flag="--charge-session", Prefix="Orae-Charge-";
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out int id);
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out int id);

        static string Executable { get { return Assembly.GetExecutingAssembly().Location; } }
        readonly object sync=new object();
        NamedPipeServerStream channel;
        bool disposed;

        static string PipeName(Guid key) { return Prefix+key.ToString("N"); }

        static NamedPipeServerStream Create(Guid key)
        {
            var security=new PipeSecurity();
            security.SetAccessRuleProtection(true,false);
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
                PipeAccessRights.FullControl,AccessControlType.Deny));
            using (var me=WindowsIdentity.GetCurrent())
                security.AddAccessRule(new PipeAccessRule(me.User,PipeAccessRights.FullControl,AccessControlType.Allow));
            return new NamedPipeServerStream(PipeName(key),PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,256,256,security);
        }

        static void Connect(NamedPipeServerStream pipe, Guid key)
        {
            int parent;
            using (var current=Process.GetCurrentProcess()) parent=current.Id;
            var info=new ProcessStartInfo {
                FileName=Executable, WorkingDirectory=Environment.SystemDirectory,
                UseShellExecute=true, Verb="runas", WindowStyle=ProcessWindowStyle.Hidden,
                Arguments=Flag+" "+parent.ToString(CultureInfo.InvariantCulture)+" "+key.ToString("N")
            };
            using (var child=Process.Start(info)) {
                if (child==null) throw new IOException();
                var wait=pipe.BeginWaitForConnection(null,null);
                using (var signal=wait.AsyncWaitHandle) {
                    if (!signal.WaitOne(10000)) throw new TimeoutException();
                    pipe.EndWaitForConnection(wait);
                }
                int id;
                if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out id) || child.Id!=id || child.HasExited)
                    throw new IOException();
            }
        }

        // Called by a single background worker. A read may open a session only on explicit connection.
        public ChargeState Send(ChargeRequest request, bool connect)
        {
            try {
                NamedPipeServerStream pipe;
                Guid key=Guid.Empty;
                lock (sync) {
                    if (disposed) return ChargeState.Lost;
                    if (channel==null) {
                        if (!connect || request!=ChargeRequest.Read) return ChargeState.Lost;
                        key=Guid.NewGuid();
                        channel=Create(key);
                    }
                    pipe=channel;
                }
                if (key!=Guid.Empty) Connect(pipe,key);
                pipe.WriteByte((byte)request);
                pipe.Flush();
                byte[] response=new byte[1];
                var read=pipe.BeginRead(response,0,1,null,null);
                using (var signal=read.AsyncWaitHandle) {
                    if (!signal.WaitOne(9000)) throw new TimeoutException();
                    if (pipe.EndRead(read)!=1 || response[0]<(byte)ChargeState.Limited ||
                        response[0]>(byte)ChargeState.Unconfirmed) throw new IOException();
                }
                var state=(ChargeState)response[0];
                if (state==ChargeState.Unsupported) Disconnect();
                return state;
            } catch (Exception e) {
                Disconnect();
                var win=e as Win32Exception;
                if (win!=null && win.NativeErrorCode==1223) return ChargeState.Canceled;
                return request==ChargeRequest.Read ? ChargeState.Lost : ChargeState.Unconfirmed;
            }
        }
        void Disconnect()
        {
            lock (sync) {
                if (channel!=null) channel.Dispose();
                channel=null;
            }
        }
        public void Dispose()
        {
            lock (sync) disposed=true;
            Disconnect();
        }

        public static bool IsSession(string[] args) { return args.Length>0 && args[0]==Flag; }
        public static int Serve(string[] args)
        {
            Guid key;
            int owner;
            if (args.Length!=3 || !IsSession(args) ||
                !Int32.TryParse(args[1],NumberStyles.None,CultureInfo.InvariantCulture,out owner) || owner<=0 ||
                !Guid.TryParseExact(args[2],"N",out key) || key==Guid.Empty) return 2;
            try {
                using (var identity=WindowsIdentity.GetCurrent())
                    if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 3;
                using (var parent=Process.GetProcessById(owner))
                using (var pipe=new NamedPipeClientStream(".",PipeName(key),PipeDirection.InOut,PipeOptions.None,
                        TokenImpersonationLevel.Identification)) {
                    if (!String.Equals(parent.MainModule.FileName,Executable,StringComparison.OrdinalIgnoreCase)) return 4;
                    pipe.Connect(8000);
                    int pid;
                    if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out pid) || pid!=owner) return 4;
                    while (true) {
                        int code=pipe.ReadByte();
                        if (code<0 || parent.HasExited) return 0;
                        if (code<(int)ChargeRequest.Read || code>(int)ChargeRequest.RemoveLimit) return 5;
                        var state=AcerChargeDevice.Execute((ChargeRequest)code);
                        pipe.WriteByte((byte)state);
                        pipe.Flush();
                    }
                }
            } catch (IOException) { return 0; } // UI closed, including unexpected termination.
            catch { return 6; }
        }
    }
}
