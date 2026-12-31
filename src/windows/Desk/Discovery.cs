// Discovery only. A matching beacon suggests an OS-paired computer but never authorizes sync.
// 16 bytes in network order: LUN3, role/channel, port, random nonce (4), SHA256(first 10 + MAC bytes)[:6].
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;
using System.Security.Cryptography;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Lunifier.Windows.Core;

namespace Desk;

sealed partial class PanelView {
    readonly StackPanel nearby=new(){Spacing=6};
    readonly TextBlock discovery=Label("");
    readonly TextBlock localAddress=Label("Bluetooth address unavailable");
    readonly Button find=new(){Content="Find computers"};
    CancellationTokenSource? search;
    BluetoothLEAdvertisementWatcher? watcher;
    BluetoothLEAdvertisementPublisher? publisher;
    static byte[] Beacon(string mac,int channel,int port){
        byte[] data=[76,85,78,51,(byte)channel,(byte)port,..RandomNumberGenerator.GetBytes(4)];
        return [..data,..SHA256.HashData([..data,..Convert.FromHexString(mac.Replace(":",""))])[..6]];
    }
    static bool MatchesBeacon(byte[] data,string mac) =>
        data.Length==16 && data.AsSpan(0,4).SequenceEqual("LUN3"u8) &&
        (data[4] & 127) is >=1 and <=3 && data[5] is >=1 and <=30 &&
        SHA256.HashData([..data[..10],..Convert.FromHexString(mac.Replace(":",""))])[..6].SequenceEqual(data[10..]);
    async Task<string> LocalAddress(){
        try{
            var adapter=await BluetoothAdapter.GetDefaultAsync();
            if(adapter!=null)return BluetoothEndPoint.FormatMac(adapter.BluetoothAddress);
        }catch{}
        return "";
    }
    void StopSearch(){
        search?.Cancel();
        search=null;
        try{watcher?.Stop();}catch{}
        try{publisher?.Stop();}catch{}
        watcher=null;
        publisher=null;
        find.Content="Find computers";
    }
    async void FindPeers(){
        if(search!=null){StopSearch();discovery.Text="Search stopped.";return;}
        var session=search=new CancellationTokenSource();
        var token=session.Token;
        nearby.Children.Clear();
        find.Content="Stop search";
        discovery.Text="Looking for paired computers for 30 seconds…";
        try{
            var mac=await LocalAddress();
            token.ThrowIfCancellationRequested();
            if(!ValidPeer(mac))throw new InvalidOperationException();
            var pairs=new Dictionary<string,string>();
            foreach(var info in await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true))){
                token.ThrowIfCancellationRequested();
                using var device=await BluetoothDevice.FromIdAsync(info.Id);
                if(device!=null && device.DeviceInformation.Pairing.IsPaired)
                    pairs[BluetoothEndPoint.FormatMac(device.BluetoothAddress)]=info.Name;
            }
            token.ThrowIfCancellationRequested();
            var found=new HashSet<string>();
            void Receive(byte[] data){
                if(data.Length!=16 || !data.AsSpan(0,4).SequenceEqual("LUN3"u8))return;
                Root.DispatcherQueue.TryEnqueue(()=>{
                    if(token.IsCancellationRequested || closed)return;
                    foreach(var (addressKey,name) in pairs){
                        if(found.Contains(addressKey) || !MatchesBeacon(data,addressKey))continue;
                        found.Add(addressKey);
                        int channel=data[4]&127;
                        nearby.Children.Add(ActionButton($"{name} · {addressKey[^5..]} · Channel {channel}",()=>{
                            if(linkToggle.IsOn)return;
                            StopSearch();
                            address.Text=addressKey;
                            remote.SelectedIndex=channel-1;
                            if(data[4]<128 && home.SelectedIndex+1>channel)port.SelectedIndex=data[5]-1;
                            listen.IsOn=data[4]>127;
                            discovery.Text=$"{name} · {addressKey}";
                            nearby.Children.Clear();
                        }));
                    }
                });
            }
            watcher=new BluetoothLEAdvertisementWatcher();
            watcher.Received+=(_,args)=>{
                foreach(var uuid in args.Advertisement.ServiceUuids)Receive(uuid.ToByteArray(true));
                foreach(var field in args.Advertisement.ManufacturerData){
                    if(field.CompanyId!=0xffff || field.Data.Length!=16)continue;
                    using var reader=DataReader.FromBuffer(field.Data);
                    var bytes=new byte[16]; reader.ReadBytes(bytes); Receive(bytes);
                }
            };
            watcher.Start();
            publisher=new BluetoothLEAdvertisementPublisher();
            using var writer=new DataWriter();
            writer.WriteBytes(Beacon(mac,home.SelectedIndex+1,port.SelectedIndex+1));
            publisher.Advertisement.ManufacturerData.Add(new BluetoothLEManufacturerData(0xffff,writer.DetachBuffer()));
            publisher.Start();
            await Task.Delay(30000,token);
            if(!token.IsCancellationRequested)
                discovery.Text=found.Count>0?"Choose a computer.":publisher.Status!=BluetoothLEAdvertisementPublisherStatus.Started?
                    "Advertising unavailable. Try manual setup.":"No matches. Check pairing and start a search on both computers.";
        }catch(OperationCanceledException){}
        catch{if(!token.IsCancellationRequested)discovery.Text="Check Bluetooth permissions or use manual setup.";}
        finally{if(search==session)StopSearch();session.Dispose();}
    }
}
