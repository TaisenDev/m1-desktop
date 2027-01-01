using System.Xml.Linq;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Buffers.Binary;

internal static partial class Program
{
    static void StreamDesktop(string[] args, CancellationToken token, Action<string> report)
    {
        int output = args.Length > 0 ? int.Parse(args[0]) : 1;
        int fps = args.Length > 1 ? int.Parse(args[1]) : 60;
        if (output < 0 || fps is not (30 or 60)) throw new ArgumentException("Usage: m1-desktop [DXGI output] [30|60]");
        using var ipad = ConnectUsb();
        using var stream = ipad.GetStream();
        using var monitor = new Process();
        if (args.Length == 0)
        {
            report("Starting display");
            monitor.StartInfo = MonitorOptions();
            monitor.Start();
            if (!int.TryParse(monitor.StandardOutput.ReadLine(), out output) || output < 0)
                throw new IOException("No secondary 1024 x 768 display found. Run the sender as administrator.");
        }
        using var lifetime = args.Length == 0 ? monitor.StandardInput : null;
        var window = new MiniDisplay.FrameWindow();
        int failures = 0;
        while (!token.IsCancellationRequested)
        {
            if (failures > 0)
            {
                report("Restoring capture · USB connected");
                if (token.WaitHandle.WaitOne(Math.Min(2000, failures * 300))) break;
                if (Disconnected(ipad)) return;
                if (args.Length == 0)
                {
                    if (monitor.HasExited) return;
                    // DXGI output indices can change after an exclusive fullscreen transition.
                    monitor.StandardInput.WriteLine("refresh");
                    if (!int.TryParse(monitor.StandardOutput.ReadLine(), out output)) return;
                    if (output < 0)
                    {
                        failures = Math.Min(7, failures + 1);
                        continue;
                    }
                }
            }
            var started = Stopwatch.StartNew();
            try
            {
                report("Connected · USB");
                SendFrames(EncoderOptions(output, fps), ipad, stream, token, report, window);
            }
            catch (EndOfStreamException) when (!token.IsCancellationRequested)
            {
                if (Disconnected(ipad)) return;
                failures = started.Elapsed.TotalSeconds > 3 ? 1 : Math.Min(7, failures + 1);
            }
        }
    }

    static bool Disconnected(TcpClient ipad) =>
        ipad.Client.Poll(0, SelectMode.SelectRead) && ipad.Available == 0;

    static ProcessStartInfo EncoderOptions(int output, int fps)
    {
        return new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FFmpeg", "bin", "ffmpeg.exe"),
            $"-hide_banner -loglevel warning -nostdin -f lavfi -i ddagrab=output_idx={output}:framerate={fps}:dup_frames=0 " +
            "-fps_mode passthrough -an -c:v h264_nvenc -preset p3 -tune ull -profile:v high -level:v 4.1 -bf 0 -refs 1 -delay 0 -rc-lookahead 0 " +
            $"-g {fps} -rc vbr -cq 18 -b:v 10M -maxrate 16M -bufsize 512k -zerolatency 1 -flush_packets 1 -flvflags no_duration_filesize -f flv pipe:1")
        {
            RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true
        };
    }

    static bool PreferredLeft() =>
        Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\m1-desktop", "Left", 1) is not 0;

    static void SendFrames(ProcessStartInfo options, TcpClient ipad, NetworkStream stream, CancellationToken token, Action<string> report, MiniDisplay.FrameWindow window)
    {
        using var encoder = Process.Start(options)!;
        void StopEncoder()
        {
            try
            {
                if (!encoder.HasExited) encoder.Kill();
            }
            catch (InvalidOperationException) { } // The process already exited.
        }

        using var cancellation = token.Register(StopEncoder);
        int sent = 0;
        var interval = Stopwatch.StartNew();
        using var disconnect = new System.Threading.Timer(_ =>
        {
            try
            {
                if (Disconnected(ipad))
                {
                    StopEncoder();
                    return;
                }
                int count = Interlocked.Exchange(ref sent, 0);
                double seconds = interval.Elapsed.TotalSeconds;
                interval.Restart();
                report(count == 0 ? "USB · No new frames" : $"USB · {count / seconds:F0} FPS sent");
            }
            catch (SocketException) { StopEncoder(); }
            catch (ObjectDisposedException) { }
        }, null, 1000, 1000);
        try
        {
            using var input = encoder.StandardOutput.BaseStream;
            var header = new byte[13];
            input.ReadExactly(header);
            var packet = new byte[4194304 + 4];
            while (true)
            {
                input.ReadExactly(header.AsSpan(0, 11));
                int size = header[1] << 16 | header[2] << 8 | header[3];
                if (size > packet.Length - 4) throw new IOException("Video packet too large.");
                input.ReadExactly(packet.AsSpan(4, size));
                if (header[0] == 9 && size >= 5 && packet[5] != 2)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(packet, size);
                    if (packet[5] == 1) window.Prepare(ipad, packet);
                    stream.Write(packet, 0, size + 4);
                    if (packet[5] == 1) Interlocked.Increment(ref sent);
                }
                input.ReadExactly(header.AsSpan(0, 4));
            }
        }
        finally
        {
            if (!encoder.HasExited) encoder.Kill();
        }
    }

    static TcpClient OpenMux()
    {
        var client = new TcpClient { NoDelay = true, ReceiveTimeout = 5000, SendTimeout = 2000 };
        try
        {
            client.Connect(IPAddress.Loopback, 27015);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    static TcpClient ConnectUsb()
    {
        using var listener = OpenMux();
        var devices = Request(listener, "ListDevices", "");
        var usb = Value(devices, "DeviceList")?.Elements("dict")
            .Where(item => Value(Value(item, "Properties"), "ConnectionType")?.Value == "USB")
            .ToArray() ?? [];
        if (usb.Length != 1) throw new IOException("Connect exactly one Apple device via USB.");
        int device = int.Parse(Value(usb[0], "DeviceID")!.Value);

        var tunnel = OpenMux();
        try
        {
            ushort port = BinaryPrimitives.ReverseEndianness((ushort)48321);
            var result = Request(tunnel, "Connect",
                $"<key>DeviceID</key><integer>{device}</integer>" +
                $"<key>PortNumber</key><integer>{port}</integer>");
            if (Value(result, "Number")?.Value != "0")
                throw new IOException("Open Mini on the iPad");
            var hello = new byte[4];
            tunnel.GetStream().ReadExactly(hello);
            if (!hello.AsSpan().SequenceEqual("M1V1"u8)) throw new InvalidOperationException("Incompatible viewer.");

            return tunnel;
        }
        catch
        {
            tunnel.Dispose();
            throw;
        }
    }

    static XElement Value(XElement dict, string key) =>
        dict?.Elements("key").FirstOrDefault(entry => entry.Value == key)?.ElementsAfterSelf().FirstOrDefault();

    static XElement Request(TcpClient client, string command, string fields)
    {
        var stream = client.GetStream();
        byte[] body = System.Text.Encoding.UTF8.GetBytes(
            $"<plist version=\"1.0\"><dict><key>MessageType</key><string>{command}</string>{fields}</dict></plist>");
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write(body.Length + 16);
        writer.Write(1); // usbmux plist protocol
        writer.Write(8);
        writer.Write(1);
        writer.Write(body);
        writer.Flush();
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        int size = reader.ReadInt32();
        if (size < 16 || size > 1048576 || reader.ReadInt32() != 1 ||
            reader.ReadInt32() != 8 || reader.ReadInt32() != 1)
            throw new IOException("Invalid USB response.");
        byte[] response = new byte[size - 16];
        stream.ReadExactly(response);
        return XElement.Parse(System.Text.Encoding.UTF8.GetString(response)).Element("dict");
    }
}
