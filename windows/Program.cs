using System.Xml.Linq;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Buffers.Binary;

try
{
    Console.WriteLine("m1-desktop   /   USB + NVENC");
    int output = args.Length > 0 ? int.Parse(args[0]) : 1;
    int fps = args.Length > 1 ? int.Parse(args[1]) : 60;
    if (output < 0 || fps is not (30 or 60)) throw new ArgumentException("Usage: m1-desktop [DXGI output] [30|60]");
    using var ipad = WaitForViewer();
    using var stream = ipad.GetStream();
    using var monitor = new Process();
    if (args.Length == 0)
    {
        monitor.StartInfo = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "monitor.exe"))
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true
        };
        monitor.Start();
        if (!int.TryParse(monitor.StandardOutput.ReadLine(), out output) || output < 0)
            throw new IOException("No secondary 1024 x 768 display found. Run the sender as administrator.");
    }
    Console.WriteLine($"DXGI output {output} at {fps} FPS. Press Ctrl+C to exit.");
    var options = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FFmpeg", "bin", "ffmpeg.exe"),
        $"-hide_banner -loglevel warning -nostdin -f lavfi -i ddagrab=output_idx={output}:framerate={fps}:dup_frames=0 " +
        "-an -c:v h264_nvenc -preset p3 -tune ull -profile:v high -level:v 4.1 -bf 0 " +
        $"-g {fps} -rc cbr -b:v 16M -bufsize 1M -zerolatency 1 -flush_packets 1 -flvflags no_duration_filesize -f flv pipe:1")
    {
        RedirectStandardOutput = true, UseShellExecute = false
    };
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, key) =>
    {
        key.Cancel = true;
        stop.Cancel();
    };
    while (!stop.IsCancellationRequested)
    {
        bool left = PreferredLeft();
        try
        {
            SendFrames(options, ipad, stream, stop.Token);
        }
        catch (EndOfStreamException) when (stop.IsCancellationRequested)
        {
            break;
        }
        catch (EndOfStreamException) when (args.Length == 0 && !monitor.HasExited && left != PreferredLeft())
        {
            // Moving a display invalidates Desktop Duplication while USB stays connected.
            Thread.Sleep(500);
        }
    }
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    Console.Error.WriteLine("Check Apple Mobile Device Service, Mini, FFmpeg and the extended 1024 x 768 display.");
    Environment.ExitCode = 1;
    if (!Console.IsInputRedirected && !Console.IsOutputRedirected)
    {
        Console.WriteLine("Press any key to close.");
        Console.ReadKey(true);
    }
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static bool ReadSide() =>
    Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\m1-desktop", "Left", 1) is not 0;

static bool PreferredLeft() => !OperatingSystem.IsWindows() || ReadSide();

static void SendFrames(ProcessStartInfo options, TcpClient ipad, NetworkStream stream, CancellationToken token)
{
    using var encoder = Process.Start(options)!;
    using var cancellation = token.Register(() =>
    {

        if (!encoder.HasExited) encoder.Kill();
    });
    using var disconnect = new Timer(_ =>
    {
        if (ipad.Client.Poll(0, SelectMode.SelectRead) && ipad.Available == 0 && !encoder.HasExited)
            encoder.Kill();
    }, null, 1000, 1000);
    try
    {
        using var input = encoder.StandardOutput.BaseStream;
        var header = new byte[13];
        input.ReadExactly(header);
        var packet = new byte[4194304];
        while (true)
        {
            input.ReadExactly(header.AsSpan(0, 11));
            int size = header[1] << 16 | header[2] << 8 | header[3];
            if (size > packet.Length) throw new IOException("Video packet too large.");
            input.ReadExactly(packet.AsSpan(0, size));
            if (header[0] == 9)
            {
                BinaryPrimitives.WriteInt32LittleEndian(header, size);
                stream.Write(header, 0, 4);
                stream.Write(packet, 0, size);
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

static TcpClient WaitForViewer()
{
    string lastMessage = null;
    while (true)
    {
        try
        {
            return ConnectUsb();
        }
        catch (Exception error) when (error is IOException or SocketException)
        {
            string message = error is SocketException
                ? "Waiting for Apple Mobile Device Service. Check that the service is running."
                : error.Message;
            if (message != lastMessage)
            {
                Console.WriteLine(message + " Retrying automatically. Press Ctrl+C to quit.");
                lastMessage = message;
            }
            Thread.Sleep(2000);
        }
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
            throw new IOException("USB detected. Open Mini on the iPad and keep it in the foreground.");
        var hello = new byte[4];
        tunnel.GetStream().ReadExactly(hello);
        if (!hello.AsSpan().SequenceEqual("M1V1"u8)) throw new InvalidOperationException("Incompatible viewer.");
        Console.WriteLine("Mini connected via USB.");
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
