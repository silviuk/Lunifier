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
