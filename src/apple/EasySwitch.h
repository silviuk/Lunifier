// Private to Receiver.c. A serial worker owns the run loop and its HID handles.
#include <unistd.h>
static _Atomic int32_t watchGeneration;
int32_t lunifier_reset_watch(void) { return ++watchGeneration; }

typedef struct {
    uint8_t host, keys, mask, owned;
    bool down;
} Route;

static int hostEvent(const Route *route, const uint8_t *p) {
    if(!p[2] || p[2]==255) return 0;
    if(p[2]==route->host && !p[3] && p[4]<3 && p[5]<3 && p[4]!=p[5]) return p[5]+1;
    if(p[2]==route->keys && p[3]==32) {
        for(int i=4;i<=16;i+=3)
            if(!p[i] && p[i+1]>=209 && p[i+1]<=211 && p[i+2]==1 &&
               (route->mask & (1u<<(p[i+1]-209)))) return p[i+1]-208;
    }
    return 0;
}

typedef struct {
    IOHIDDeviceRef device;
    uint64_t id;
    bool direct, answered, error;
    HostPress press;
    int32_t generation, options;
    uint8_t input[128], reply[20], query[20];
    Route routes[6];
} KeyPort;

static void keyReport(void *context, IOReturn code, void *sender, IOHIDReportType type,
                      uint32_t reportID, uint8_t *p, CFIndex count) {
    KeyPort *port=context;
    if(code || type!=kIOHIDReportTypeInput || reportID!=17 || count!=20 ||
       p[0]!=17 || port->generation!=watchGeneration) return;
    if(port->direct ? p[1]!=255 : (p[1]<1 || p[1]>6)) return;
    Route *route=&port->routes[port->direct ? 0 : p[1]-1];
    int target=(port->options&1) ? hostEvent(route,p) : 0;
    if((port->options&2) && (route->mask&8) && p[2]==route->keys && p[3]==0) {
        bool held=false;
        for(int i=4;i<12;i+=2) if(!p[i] && p[i+1]==208) held=true;
        if(route->down && !held) target=-1;
        route->down=held;
    }
    if(target) port->press(port->generation,port->id,p[1],target);
    if(port->answered || p[1]!=port->query[1]) return;
    if(!memcmp(p,port->query,4)) {
        memcpy(port->reply,p,20);
        port->answered=true;
    } else if(p[2]==255 && !memcmp(p+3,port->query+2,2)) port->error=true;
}

static bool askKey(KeyPort *port,uint8_t slot,uint8_t feature,uint8_t fn,uint8_t a,uint8_t b,uint8_t flags) {
    if(port->generation!=watchGeneration) return false;
    uint8_t packet[20]={17,slot,feature,(uint8_t)(fn*16+11),a,b,0,0,0,flags};
    if(b==208) { packet[6]=flags; packet[9]=0; }
    memcpy(port->query,packet,20);
    port->answered=port->error=false;
    if(IOHIDDeviceSetReport(port->device,kIOHIDReportTypeOutput,17,packet,20)) return false;
    CFAbsoluteTime end=CFAbsoluteTimeGetCurrent()+0.22;
    while(!port->answered && !port->error && port->generation==watchGeneration && CFAbsoluteTimeGetCurrent()<end)
        CFRunLoopRunInMode(kCFRunLoopDefaultMode,0.01,true);
    return port->answered && !port->error;
}

static void subscribeKeys(KeyPort *port,int index) {
    uint8_t slot=port->direct ? 255 : index+1;
    Route *route=&port->routes[index];
    uint8_t *r=port->reply;
    if(!askKey(port,slot,0,0,24,20,0) || !r[4] || r[4]==255) return;
    route->host=r[4];
    if(!askKey(port,slot,0,0,27,4,0) || !r[4] || r[4]==255) return;
    uint8_t keys=r[4];
    if(route->keys!=keys) {
        if(!askKey(port,slot,keys,0,0,0,0) || r[4]>96) return;
        uint8_t count=r[4], mask=0;
        for(int i=0;i<count;i++) {
            if(!askKey(port,slot,keys,1,i,0,0)) return;
            if(!r[4] && r[5]==208 && (r[8]&0xa0)==0x20) mask|=8;
            if(!r[4] && r[5]>=209 && r[5]<=211 && (r[12]&4)) mask|=1u<<(r[5]-209);
        }
        route->keys=keys;
        route->mask=mask;
        route->owned=0;
        route->down=false;
    }
    if((port->options&2) && (route->mask&8) && askKey(port,slot,keys,2,0,208,0) &&
       !r[4] && r[5]==208 && !(r[6]&0x55) && !r[7] && (!r[8] || r[8]==208) && !r[9]) {
        route->down=false;
        route->owned|=8;
        askKey(port,slot,keys,3,0,208,3);
    }
    if(!(port->options&1)) return;
    for(int i=0;i<3;i++) {
        if(!(route->mask & (1u<<i))) continue;
        if(!askKey(port,slot,keys,2,0,209+i,0) || r[4] || r[5]!=209+i || (r[6]&5) || (r[9]&1)) continue;
        // Only toggle temporary event reporting, leaving normal Easy-Switch handling intact.
        route->owned|=1u<<i;
        askKey(port,slot,keys,3,0,209+i,3);
    }
}

static void closeKeys(KeyPort *port) {
    IOHIDDeviceRef d=port->device;
    IOHIDDeviceRegisterInputReportCallback(d,port->input,sizeof port->input,NULL,NULL);
    IOHIDDeviceUnscheduleFromRunLoop(d,CFRunLoopGetCurrent(),kCFRunLoopDefaultMode);
    for(int i=0;i<6;i++) for(int k=0;k<4;k++) {
        if(!(port->routes[i].owned & (1u<<k))) continue;
        uint8_t q[20]={17,port->direct ? 255 : (uint8_t)(i+1),port->routes[i].keys,59,0,(uint8_t)(209+k),0,0,0,2};
        if(k==3) { q[5]=208; q[6]=2; q[9]=0; }
        IOHIDDeviceSetReport(d,kIOHIDReportTypeOutput,17,q,20);
    }
    IOHIDDeviceClose(d,0);
    CFRelease(d);
    *port=(KeyPort){0};
}

void lunifier_watch(int32_t generation, int32_t family, int32_t options, HostPress press) {
    if(!press || family<0 || family>4) return;
    KeyPort ports[128]={0};
    while(generation==watchGeneration) {
        IOHIDDeviceRef devices[128];
        int count=0;
        enumerate(0,family,0,NULL,NULL,0,0,devices,&count);
        for(int j=0;j<128;j++) {
            if(!ports[j].device) continue;
            bool present=false;
            for(int i=0;i<count;i++) if(deviceID(devices[i])==ports[j].id) present=true;
            if(!present) closeKeys(&ports[j]);
        }
        for(int i=0;i<count;i++) {
            IOHIDDeviceRef d=devices[i];
            uint64_t id=deviceID(d);
            KeyPort *freePort=NULL;
            for(int j=0;j<128;j++) {
                if(ports[j].id==id) { freePort=NULL; break; }
                if(!ports[j].device) freePort=&ports[j];
            }
            if(!id || !freePort || generation!=watchGeneration || IOHIDDeviceOpen(d,0)) {
                CFRelease(d);
                continue;
            }
            *freePort=(KeyPort){.device=d,.id=id,.generation=generation,.options=options,.press=press,
                                .direct=directDevice(d,property(d,CFSTR(kIOHIDProductIDKey)))};
            IOHIDDeviceScheduleWithRunLoop(d,CFRunLoopGetCurrent(),kCFRunLoopDefaultMode);
            IOHIDDeviceRegisterInputReportCallback(d,freePort->input,sizeof freePort->input,keyReport,freePort);
        }
        for(int j=0;j<128 && generation==watchGeneration;j++)
            if(ports[j].device)
                for(int i=0;i<(ports[j].direct ? 1 : 6);i++) subscribeKeys(&ports[j],i);
        CFAbsoluteTime end=CFAbsoluteTimeGetCurrent()+(count ? 15 : 4);
        while(generation==watchGeneration && CFAbsoluteTimeGetCurrent()<end)
            if(CFRunLoopRunInMode(kCFRunLoopDefaultMode,0.1,false)==kCFRunLoopRunFinished) usleep(100000);
    }
    for(int j=0;j<128;j++) if(ports[j].device) closeKeys(&ports[j]);
}
