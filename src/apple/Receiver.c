#include "Receiver.h"
#include <IOKit/hid/IOHIDManager.h>
#include <string.h>

static int property(IOHIDDeviceRef d, CFStringRef key) {
    CFTypeRef value = IOHIDDeviceGetProperty(d, key);
    int number = 0;
    if (value && CFGetTypeID(value)==CFNumberGetTypeID())
        CFNumberGetValue(value,kCFNumberIntType,&number);
    return number;
}

typedef struct { uint8_t slot, feature; } Answer;
static void received(void *context, IOReturn code, void *sender, IOHIDReportType type,
                     uint32_t reportID, uint8_t *bytes, CFIndex count) {
    Answer *a = context;
    if (code || type!=kIOHIDReportTypeInput || reportID!=17 || count!=20 ||
        bytes[0]!=17 || bytes[1]!=a->slot || bytes[2] || bytes[3]!=13 ||
        !bytes[4] || bytes[4]==255) return;
    a->feature=bytes[4];
}

static int useDevice(IOHIDDeviceRef target, int channel, int selected, bool direct) {
    if (IOHIDDeviceOpen(target,0)!=kIOReturnSuccess) return -1;
    uint8_t input[128]={0};
    Answer answer={0};
    CFRunLoopRef loop=CFRunLoopGetCurrent();
    IOHIDDeviceScheduleWithRunLoop(target,loop,kCFRunLoopDefaultMode);
    IOHIDDeviceRegisterInputReportCallback(target,input,sizeof input,received,&answer);
    int result=0;
    for (int index=1;index<=(direct ? 1 : 6);index++) {
        uint8_t slot=direct ? 255 : (uint8_t)index;
        if(!direct && selected && selected!=slot) continue;
        answer=(Answer){slot,0};
        uint8_t query[20]={17,slot,0,13,24,20};
        if(IOHIDDeviceSetReport(target,kIOHIDReportTypeOutput,17,query,20)) {result=-3;break;}
        CFAbsoluteTime end=CFAbsoluteTimeGetCurrent()+0.25;
        while(!answer.feature && CFAbsoluteTimeGetCurrent()<end)
            CFRunLoopRunInMode(kCFRunLoopDefaultMode,0.02,true);
        if(!answer.feature) continue;
        if(channel) {
            uint8_t command[20]={17,slot,answer.feature,29,(uint8_t)(channel-1)};
            if(IOHIDDeviceSetReport(target,kIOHIDReportTypeOutput,17,command,20)) {result=-3;break;}
        }
        result |= 1 << (index-1);
    }
    IOHIDDeviceRegisterInputReportCallback(target,input,sizeof input,NULL,NULL);
    IOHIDDeviceUnscheduleFromRunLoop(target,loop,kCFRunLoopDefaultMode);
    IOHIDDeviceClose(target,0);
    return result;
}

// A direct peripheral must expose the same Logitech control collection used on Linux.
static bool directDevice(IOHIDDeviceRef device, int pid) {
    CFTypeRef transport=IOHIDDeviceGetProperty(device,CFSTR(kIOHIDTransportKey));
    return transport && CFGetTypeID(transport)==CFStringGetTypeID() &&
        CFStringHasPrefix((CFStringRef)transport,CFSTR("Bluetooth")) &&
        ((pid & 0xff00)==0xb000 || (pid & 0xff00)==0xb300) &&
        IOHIDDeviceConformsTo(device,0xff43,0x0202);
}

// Receiver-only mode returns a slot mask. Combined mode reports a device count.
static int combineResults(int paired, int slots) {
    if(paired<0 || slots<0) return -3;
    return paired + __builtin_popcount((unsigned)slots);
}

int32_t lunifier_receiver(int32_t channel, int32_t family, int32_t selected, DeviceReport report, void *context) {
    if (channel<0 || channel>3 || family<0 || family>4 || selected<0 || selected>6) return -1;
    IOHIDManagerRef manager = IOHIDManagerCreate(NULL,0);
    if (!manager) return -1;
    int vendor = 0x046d;
    CFNumberRef vid = CFNumberCreate(NULL,kCFNumberIntType,&vendor);
    const void *keys[]={CFSTR(kIOHIDVendorIDKey)}, *values[]={vid};
    CFDictionaryRef match=CFDictionaryCreate(NULL,keys,values,1,&kCFTypeDictionaryKeyCallBacks,&kCFTypeDictionaryValueCallBacks);
    IOHIDManagerSetDeviceMatching(manager,match);
    CFRelease(match);
    CFRelease(vid);
    CFSetRef devices=IOHIDManagerCopyDevices(manager);
    int result=-1;
    IOHIDDeviceRef target=NULL, paired[128];
    int pairedCount=0;
    if (!devices || CFSetGetCount(devices)>128) goto done;
    const void *list[128];
    CFSetGetValues(devices,list);
    for(CFIndex i=0;i<CFSetGetCount(devices);i++) {
        IOHIDDeviceRef device=(IOHIDDeviceRef)list[i];
        int pid=property(device,CFSTR(kIOHIDProductIDKey));
        if (property(device,CFSTR(kIOHIDVendorIDKey))!=vendor) continue;
        if((family==3 || family==4) && directDevice(device,pid)) {
            paired[pairedCount++]=device;
            continue;
        }
        if(family==3) continue;
        if (!(pid==0xc548 || pid==0xc547 || pid==0xc52b || pid==0xc532 || pid==0xc52f) ||
            !IOHIDDeviceConformsTo(device,0xff00,2)) continue;
        int bolt=pid==0xc548 || pid==0xc547;
        if ((family==1 && !bolt) || (family==2 && bolt)) continue;
        if(target) { result=-2; goto done; }
        target=device;
    }
    result=0;
    if (family==3 || family==4) {
        for(int i=0;i<pairedCount;i++) {
            int value=useDevice(paired[i],channel,0,true);
            char name[256]={0};
            CFTypeRef product=IOHIDDeviceGetProperty(paired[i],CFSTR(kIOHIDProductKey));
            if(product && CFGetTypeID(product)==CFStringGetTypeID() &&
               !CFStringGetCString((CFStringRef)product,name,sizeof name,kCFStringEncodingUTF8)) name[0]=0;
            report(context,name[0]?name:"Logitech device","Bluetooth",0,value);
            if(value<0 || (channel && !value)) { result=-3; break; }
            result+=value;
        }
    }
    if(target && result>=0) {
        if(family==4) selected=0;
        int slots=useDevice(target,channel,selected,false);
        int pid=property(target,CFSTR(kIOHIDProductIDKey));
        const char *type=(pid==0xc548 || pid==0xc547)?"Bolt":"Unifying";
        for(int i=1;i<=6;i++)
            if((slots>0 && (slots & (1<<(i-1)))) || selected==i)
                report(context,"Receiver",type,i,slots);
        if(family!=4) result=slots;
        else result=combineResults(result,slots);
    }
done:
    if(devices) CFRelease(devices);
    CFRelease(manager);
    return result;
}

#include <Carbon/Carbon.h>

// Reserve only Ctrl+Option+1/2/3. No keyboard monitoring or raw key logging.
static EventHotKeyRef keys[3];
static EventHandlerRef handler;
static int32_t pending;
static OSStatus shortcut(EventHandlerCallRef next, EventRef event, void *unused) {
    EventHotKeyID id;
    if (GetEventParameter(event,kEventParamDirectObject,typeEventHotKeyID,NULL,sizeof id,NULL,&id) ||
        id.signature!=0x4c554e49 || id.id<1 || id.id>3) return eventNotHandledErr;
    pending=id.id;
    return noErr;
}
int32_t lunifier_pending(void) {
    int32_t value=pending;
    pending=0;
    return value;
}
int32_t lunifier_keys(int32_t enabled) {
    pending=0;
    for(int i=0;i<3;i++) if(keys[i]) { UnregisterEventHotKey(keys[i]); keys[i]=NULL; }
    if(handler) { RemoveEventHandler(handler); handler=NULL; }
    if(!enabled) return 1;
    EventTypeSpec spec={kEventClassKeyboard,kEventHotKeyPressed};
    if(InstallApplicationEventHandler(shortcut,1,&spec,NULL,&handler)) return 0;
    UInt32 codes[]={kVK_ANSI_1,kVK_ANSI_2,kVK_ANSI_3};
    for(UInt32 i=0;i<3;i++) {
        EventHotKeyID id={0x4c554e49,i+1};
        if(RegisterEventHotKey(codes[i],controlKey|optionKey,id,GetApplicationEventTarget(),0,&keys[i])) {
            lunifier_keys(0);
            return 0;
        }
    }
    return 1;
}
