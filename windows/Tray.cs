using System.Diagnostics;
using System.Net.Sockets;

internal static partial class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        using var instance = new Mutex(true, @"Local\m1-desktop-sender", out bool first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        using var stop = new CancellationTokenSource();
        using var menu = new ContextMenuStrip();
        var status = new ToolStripMenuItem("Waiting for iPad") { Enabled = false };
        var left = new ToolStripMenuItem("Left");
        var right = new ToolStripMenuItem("Right");
        using var icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath);
        using var tray = new NotifyIcon
        {
            Icon = icon, ContextMenuStrip = menu, Text = "m1-desktop", Visible = true
        };
        menu.Items.Add(status);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(left);
        menu.Items.Add(right);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Application.ExitThread());
        menu.Opening += (_, _) =>
        {
            left.Checked = PreferredLeft();
            right.Checked = !left.Checked;
        };

        async Task SetSide(bool onLeft)
        {
            if (PreferredLeft() == onLeft) return;
            left.Enabled = right.Enabled = false;
            try
            {
                using var helper = Process.Start(MonitorOptions(onLeft ? "--left" : "--right"));
                await helper.WaitForExitAsync();
                if (helper.ExitCode != 0) throw new IOException("Could not apply display position. Reconnect the iPad.");
            }
            catch (Exception error)
            {
                tray.ShowBalloonTip(4000, "m1-desktop", error.Message, ToolTipIcon.Warning);
            }
            finally { left.Enabled = right.Enabled = true; }
        }
        left.Click += async (_, _) => await SetSide(true);
        right.Click += async (_, _) => await SetSide(false);
        string current = "Waiting for iPad";
        using var refresh = new System.Windows.Forms.Timer { Interval = 750 };
        refresh.Tick += (_, _) =>
        {
            string message = Volatile.Read(ref current);
            if (message == status.Text) return;
            status.Text = message;
            tray.Text = "m1-desktop • " + message[..Math.Min(48, message.Length)];
        };
        refresh.Start();
        tray.ShowBalloonTip(2500, "m1-desktop", "Open Mini on the iPad. Right-click here for display position and Exit.", ToolTipIcon.Info);
        var worker = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    StreamDesktop(args, stop.Token, message => Volatile.Write(ref current, message));
                }
                catch (Exception error)
                {
                    string message = error switch
                    {
                        EndOfStreamException => "Video stopped. Check Mini and FFmpeg.",
                        SocketException => "Waiting for Apple Mobile Device Service",
                        _ => error.Message
                    };
                    Volatile.Write(ref current, message);
                    stop.Token.WaitHandle.WaitOne(2500);
                }
            }
        });
        Application.Run();
        tray.Visible = false;
        stop.Cancel();
        worker.Wait(TimeSpan.FromSeconds(3));
    }

    static ProcessStartInfo MonitorOptions(string arguments = "") =>
        new(Path.Combine(AppContext.BaseDirectory, "monitor.exe"), arguments)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true
        };
}
