using Microsoft.UI.Xaml.Controls;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;
using System.Text;

namespace Desk;

sealed partial class PanelView {
    BluetoothLEAdvertisementPublisher? broadcast;
    BluetoothLEAdvertisementWatcher? watcher;
    readonly Button announce=new(){Content="Share address for 60 seconds"};
    readonly Button find=new(){Content="Find nearby computers"};
    readonly StackPanel results=new(){Spacing=6};
    readonly TextBlock nearby=Label("Sharing broadcasts your Bluetooth address, port and computer name. Check the address before connecting.");
    void AddDiscovery() {
        body.Children.Add(nearby);
        body.Children.Add(announce);
        body.Children.Add(find);
        body.Children.Add(results);
        announce.Click+=async (_,_)=>{
            if(broadcast!=null){StopBroadcast();return;}
            announce.IsEnabled=false;
            try {
                var radio=await BluetoothAdapter.GetDefaultAsync();
                if(closed)return;
                if(radio==null || !radio.IsPeripheralRoleSupported || radio.BluetoothAddress==0)
                    throw new InvalidOperationException();
                var pub=new BluetoothLEAdvertisementPublisher();
                using var writer=new DataWriter();
                writer.WriteBytes("LUNI"u8.ToArray());
                writer.WriteByte(1);
                writer.WriteByte((byte)(port.SelectedIndex+1));
                writer.WriteBytes(Convert.FromHexString(radio.BluetoothAddress.ToString("X12")));
                writer.WriteBytes(new byte[4]);
                byte[] name=new byte[8];
                Encoding.UTF8.GetEncoder().Convert(host.Text.AsSpan(),name,true,out _,out int count,out _);
                writer.WriteBytes(name[..count]);
                pub.Advertisement.ManufacturerData.Add(new BluetoothLEManufacturerData(65535,writer.DetachBuffer()));
                var queue=Root.DispatcherQueue;
                pub.StatusChanged+=(_,ev)=>{
                    if(ev.Status==BluetoothLEAdvertisementPublisherStatus.Aborted)
                        queue.TryEnqueue(()=>{if(pub==broadcast){StopBroadcast();nearby.Text="Advertising unavailable. Enter the address manually.";}});
                };
                broadcast=pub;
                pub.Start();
                announce.Content="Stop sharing address";
                announce.IsEnabled=true;
                await Task.Delay(60000);
                if(pub==broadcast)StopBroadcast();
            } catch {StopBroadcast();nearby.Text="Cannot advertise. Check Bluetooth or enter the address manually.";}
            finally {if(!closed)announce.IsEnabled=true;}
        };
        find.Click+=async (_,_)=>{
            find.IsEnabled=false;
            results.Children.Clear();
            nearby.Text="Looking for Lunifier…";
            try {
                var queue=Root.DispatcherQueue;
                var scan=new BluetoothLEAdvertisementWatcher {ScanningMode=BluetoothLEScanningMode.Passive};
                watcher=scan;
                var seen=new HashSet<string>();
                scan.Received+=(_,ev)=>{
                    foreach(var item in ev.Advertisement.ManufacturerData) {
                        if(item.CompanyId!=65535 || item.Data.Length is <16 or >31)continue;
                        using var reader=DataReader.FromBuffer(item.Data);
                        byte[] bytes=new byte[item.Data.Length];
                        reader.ReadBytes(bytes);
                        var candidate=ParseBeacon(bytes);
                        if(candidate is not {} device)continue;
                        queue.TryEnqueue(()=>{
                            if(watcher!=scan || closed || seen.Count>=20 || !seen.Add(device.mac))return;
                            var pick=new Button {Content=$"{device.name}  ·  {device.mac}  ·  port {device.channel}"};
                            pick.Click+=(_,_)=>{
                                if(linkToggle.IsOn)return;
                                address.Text=device.mac;
                                port.SelectedIndex=device.channel-1;
                                results.Children.Clear();
                                nearby.Text="Check the address in Bluetooth settings before connecting.";
                            };
                            results.Children.Add(pick);
                        });
                    }
                };
                scan.Start();
                await Task.Delay(6000);
                if(!closed && watcher==scan)nearby.Text=scan.Status==BluetoothLEAdvertisementWatcherStatus.Aborted ?
                    "Bluetooth scan unavailable." : seen.Count==0 ? "No computers found. Share the address on the other computer first." : "Check the selected address before connecting.";
            } catch {if(!closed)nearby.Text="Bluetooth scan unavailable. Enter the address manually.";}
            finally {StopScan();if(!closed)find.IsEnabled=!linkToggle.IsOn;}
        };
    }
    static (string mac,int channel,string name)? ParseBeacon(byte[] bytes) {
        if(bytes.Length is <16 or >31 || !bytes.AsSpan(0,5).SequenceEqual("LUNI\x01"u8) || bytes[5] is <1 or >30)return null;
        var mac=string.Join(":",bytes[6..12].Select(b=>b.ToString("X2")));
        if(!ValidPeer(mac))return null;
        return (mac,bytes[5],new string(Encoding.UTF8.GetString(bytes[16..]).Where(c=>char.IsLetterOrDigit(c)||" -_.".Contains(c)).ToArray()));
    }
    void StopBroadcast(){
        var old=broadcast;broadcast=null;
        try {old?.Stop();} catch {}
        if(!closed)announce.Content="Share address for 60 seconds";
    }
    void StopScan(){
        var old=watcher;watcher=null;
        try {old?.Stop();} catch {}
    }
}
