using System;
using System.Collections.Generic;
using Lunifier.Windows.Core;

var results = new Dictionary<string, SwitchResult>();
if (LunifierService.CanRequestHandoff(results)) throw new Exception("Empty switch");
results["mouse"] = SwitchResult.Sent;
foreach (var status in Enum.GetValues<SwitchResult>())
{
    results["keyboard"] = status;
    if (LunifierService.CanRequestHandoff(results) != (status == SwitchResult.Sent))
        throw new Exception($"Unexpected handoff decision for {status}");
}
var peer = new BluetoothPeer("test");
peer.ConfirmSwitch(2, "right", .5, () => throw new Exception("Read without peer"));
Console.WriteLine("Windows handoff checks passed");

var left = new MonitorInfo { Left=-1920, Top=0, Right=0, Bottom=1080 };
var right = new MonitorInfo { Left=0, Top=-300, Right=2560, Bottom=1140 };
var screens = new List<MonitorInfo> {left,right};
if (MonitorManager.GetMonitorForPoint(screens,0,500)!=right ||
    MonitorManager.GetMonitorForPoint(screens,-1,500)!=left ||
    MonitorManager.GetMonitorForPoint(screens,30,-100)!=right)
    throw new Exception("Incorrect handoff display");
Console.WriteLine("Offset and adjacent monitor checks passed");
