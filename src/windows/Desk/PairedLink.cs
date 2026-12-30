using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Lunifier.Windows.Core;

public partial class BluetoothPeer
{
    // One fixed role per pair prevents simultaneous outgoing connections.
    // Only the existing handoff messages are accepted on this link.
    public void StartPaired(int remoteChannel,bool listenOnly=false)
    {
        if (_running || remoteChannel is < 1 or > 3 || LocalChannel is < 1 or > 3 ||
            remoteChannel==LocalChannel || BluetoothEndPoint.ParseMac(PeerAddress)==0)
            throw new InvalidOperationException("Choose a different channel and a paired peer.");
        _running=true;
        _ = Task.Run(async () => {
            while (_running) {
                try {
                    using var socket = new Socket(AF_BTH,SocketType.Stream,BTHPROTO_RFCOMM);
                    _serverSocket=socket;
                    if (!_running) break;
                    socket.SetSocketOption((SocketOptionLevel)3,unchecked((SocketOptionName)0x80000001),1);
                    socket.SetSocketOption((SocketOptionLevel)3,(SocketOptionName)2,1);
                    if (listenOnly || LocalChannel < remoteChannel) {
                        socket.Bind(new BluetoothEndPoint(0,RfcommPort));
                        socket.Listen(1);
                        using var incoming=socket.Accept();
                        if (Configured(incoming)) ReadPaired(incoming);
                    } else {
                        socket.Connect(new BluetoothEndPoint(BluetoothEndPoint.ParseMac(PeerAddress),RfcommPort));
                        if (Configured(socket)) ReadPaired(socket);
                    }
                } catch(Exception e) when (e is SocketException or IOException or ObjectDisposedException or JsonException or InvalidOperationException or FormatException or ArgumentException) {
                    if(_running) OnPeerStatusChanged?.Invoke(false);
                } finally { CloseConnection(); }
                if (_running) await Task.Delay(3000);
            }
        });
    }

    private void ReadPaired(Socket socket)
    {
        socket.SendTimeout=2000;
        lock(_connLock) {
            if(!_running)return;
            SetActiveConnection(socket);
        }
        using var stream=new NetworkStream(socket,false);
        using var reader=new StreamReader(stream,new UTF8Encoding(false,true),false);
        var line=new StringBuilder();
        long nextProbe=0;
        while (_running) {
            int c=reader.Read();
            if(c<0)return;
            if(c!='\n') {
                if(line.Length>=65536) return;
                line.Append((char)c);
                continue;
            }
            using var doc=JsonDocument.Parse(line.ToString(),new JsonDocumentOptions { MaxDepth=4 });
            line.Clear();
            if(!doc.RootElement.TryGetProperty("id",out var token) || token.GetString() is not {Length:32} id || !id.All(Uri.IsHexDigit))continue;
            if(doc.RootElement.TryGetProperty("type",out var type) &&
                type.GetString() is "SWITCH_PROBE" or "SWITCH_READY" or "SWITCH_OUT")
            {
                if(type.GetString()=="SWITCH_PROBE") {
                    if(Environment.TickCount64<nextProbe)continue;
                    nextProbe=Environment.TickCount64+250;
                }
                ProcessMessage(doc.RootElement,socket);
            }
        }
    }
}
