import Foundation
import CoreGraphics
precondition(Layout().highlights(home:1)==[0,1,2,3])
precondition(!Desk.canArm(home:1,displays:["a"],layouts:["a":Layout()]))
precondition(Layout(enabled:false).highlights(home:1).isEmpty)
precondition(Layout(channels:[0,2,0,1]).highlights(home:1)==[1])

precondition(Desk.slots(33)==[1,6] && Desk.slots(-1).isEmpty)
let frame = CGRect(x:-100,y:0,width:100,height:100)
for (i,p) in [CGPoint(x:-100,y:50),CGPoint(x:-1,y:50),CGPoint(x:-50,y:99),CGPoint(x:-50,y:0)].enumerated() {
    precondition(EdgeGate.edge(p,in:frame,percent:50)==i)
}
precondition(EdgeGate.edge(CGPoint(x:-100,y:2),in:frame,percent:50)==nil)
var layout=Layout(channels:[0,1,2,3])
precondition(layout.target(1,home:1)==nil && layout.target(2,home:1)==2)
layout.enabled=false
precondition(layout.target(2,home:1)==nil)
var gate=EdgeGate()
gate.twice=true
let touch=Contact(display:"1",edge:0,channel:2)
for t in [0.0,0.12,0.3] { precondition(gate.sample(touch,at:.zero,now:t)==nil) }
_ = gate.sample(nil,at:.zero,now:0.4)
_ = gate.sample(touch,at:.zero,now:0.5)
precondition(gate.sample(touch,at:.zero,now:0.62)==2)
precondition(gate.sample(touch,at:.zero,now:2)==nil)
_ = gate.sample(nil,at:CGPoint(x:51,y:0),now:3)
precondition(gate.sample(touch,at:.zero,now:3.2)==nil)
print("Display, guard and slot checks passed")

for home in 1...3 {
    for i in 1...3 {
        precondition(Desk.allowed(i,home:home) == (home != i))
    }
}
for value in 1...63 {
    precondition(Desk.slots(Int32(value)).count==value.nonzeroBitCount)
}
let data=try! JSONEncoder().encode(layout)
let stored=try! JSONDecoder().decode(Layout.self,from:data)
precondition(!stored.enabled && stored.channels==layout.channels)
var single=EdgeGate()
precondition(single.sample(touch,at:.zero,now:0)==nil)
precondition(single.sample(touch,at:.zero,now:0.36)==2)
precondition(single.sample(touch,at:.zero,now:10)==nil)
_ = single.sample(nil,at:CGPoint(x:51,y:0),now:11)
precondition(single.sample(touch,at:.zero,now:11.2)==nil)
precondition(single.sample(touch,at:.zero,now:11.6)==nil)
precondition(single.sample(touch,at:.zero,now:12)==2)

precondition(Handoff.address(" 10-23-45-67-89-ab ")=="10:23:45:67:89:AB")
precondition(Handoff.address("FF:FF:FF:FF:FF:FF")==nil)
precondition(Handoff.text(String(repeating:"🎧",count:2049))==nil)
precondition(Handoff.text("test\u{0}")==nil)
precondition(Handoff.decode(Data("{}".utf8))==nil)
var sender=Handoff(), receiver=Handoff()
let probe=sender.begin(channel:2,edge:"left",ratio:0.25,share:true,now:1)
let wire=try! JSONEncoder().encode(probe)
let receivedProbe=Handoff.decode(wire)!
precondition(!receiver.probe(receivedProbe,home:1,now:1))
precondition(receiver.probe(receivedProbe,home:2,now:1))
precondition(!receiver.accept(Packet(type:"SWITCH_OUT",id:probe.id,exit_edge:"right",ratio:0.5),now:1.02))
let ready=receiver.motion(probe.id,now:1.1)!
precondition(receiver.motion(probe.id,now:1.2)==nil)
let out=sender.ready(ready,now:1.2) { "Plain text" }!
precondition(out.clipboard=="Plain text" && receiver.accept(out,now:1.3))
precondition(!receiver.accept(out,now:1.4))
precondition(sender.ready(ready,now:1.5){fatalError()}==nil)
let late=sender.begin(channel:2,edge:"manual",ratio:0.5,share:true,now:2)
precondition(sender.ready(Packet(type:"SWITCH_READY",id:late.id),now:5){fatalError()}==nil)
let noText=sender.begin(channel:2,edge:"right",ratio:0.5,share:false,now:6)
precondition(sender.ready(Packet(type:"SWITCH_READY",id:noText.id),now:6.1){fatalError()}?.clipboard==nil)
print("Bluetooth handoff, replay, timeout and clipboard checks passed")

let savedLayout = ["screen": Layout(channels:[0,2,0,0])]
precondition(Desk.canArm(home:1, displays:["screen"], layouts:savedLayout))
precondition(!Desk.canArm(home:0, displays:["screen"], layouts:savedLayout))
precondition(!Desk.canArm(home:2, displays:["screen"], layouts:savedLayout))
precondition(!Desk.canArm(home:1, displays:["dock"], layouts:savedLayout))
precondition(!Desk.canArm(home:1, displays:["screen"], layouts:["screen":layout]))
precondition(!Desk.canArm(home:1, displays:["screen"], layouts:["screen":Layout(channels:[2])]))
precondition(Desk.channelName(2,label:" ")=="Channel 2")
precondition(Desk.channelName(2,label:" Office ")=="2 · Office")
var retry=Reconnect()
precondition(retry.nextDelay()==nil)
retry.connected()
precondition([retry.nextDelay(),retry.nextDelay(),retry.nextDelay(),retry.nextDelay()]==[3,6,12,nil])
retry.connected()
precondition(retry.nextDelay()==3)
print("Startup, disconnected display, channel names and reconnect checks passed")

var guarded = EdgeGate()
precondition(guarded.sample(touch,at:.zero,now:0)==nil)
precondition(guarded.sample(touch,at:.zero,now:0.36,allowed:false)==nil)
precondition(guarded.sample(touch,at:.zero,now:1)==nil)
precondition(guarded.sample(touch,at:.zero,now:2)==nil)
_ = guarded.sample(nil,at:CGPoint(x:51,y:0),now:3)
precondition(guarded.sample(touch,at:.zero,now:4)==nil)
precondition(guarded.sample(touch,at:.zero,now:4.36)==2)

for (choice,row) in [[0,0,0],[2,1,0],[3,0,1],[0,3,2],[2,3,1]].enumerated() {
    for home in 1...3 { precondition(Desk.nextChannel(choice,home:home)==row[home-1]) }
}
precondition(Desk.nextChannel(-1,home:1)==0 && Desk.nextChannel(4,home:0)==0)
print("Thumb cycles passed")
