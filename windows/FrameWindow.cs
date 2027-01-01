using System.Net.Sockets;

namespace MiniDisplay;

// The viewer echoes one byte after accepting each marked sample. Old viewers
// ignore the marker, so the first acknowledgement enables the window.
internal sealed class FrameWindow
{
    private const int Limit = 3;
    private readonly Queue<byte> pending = new();
    private byte sequence;
    private bool supported;

    public void Prepare(TcpClient ipad, Span<byte> packet)
    {
        // FLV composition time is unused for this no-B-frame, immediate renderer.
        var socket = ipad.Client;
        while (socket.Available > 0 || (supported && pending.Count >= Limit))
        {
            int ack = ipad.GetStream().ReadByte();
            if (ack < 0) throw new IOException("Viewer disconnected.");
            if (!pending.Contains((byte)ack)) continue;
            supported = true;
            while (pending.Dequeue() != ack) { }
        }

        if (!supported && pending.Count == 32) pending.Dequeue();
        sequence++;
        pending.Enqueue(sequence);
        packet[6] = (byte)'M';
        packet[7] = (byte)'1';
        packet[8] = sequence;
    }
}
