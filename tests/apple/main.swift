import Foundation
import CoreGraphics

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
