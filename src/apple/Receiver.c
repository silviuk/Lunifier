#include "Receiver.h"
#include <IOKit/hid/IOHIDManager.h>
#include <string.h>
#include <IOKit/IOKitLib.h>
#include <stdatomic.h>

static int property(IOHIDDeviceRef d, CFStringRef key) {
    CFTypeRef value = IOHIDDeviceGetProperty(d, key);
    int number = 0;
    if (value && CFGetTypeID(value)==CFNumberGetTypeID())
        CFNumberGetValue(value,kCFNumberIntType,&number);
    return number;
}

// Query six slots within one time budget. Only a matching live CHANGE_HOST
// response authorizes the command on this same open handle.
typedef struct {
    bool direct;
    unsigned requested, answered;
    uint8_t features[6];
    unsigned hostQueries, hostReplies;
    uint8_t channels[6];
} Answers;
static void received(void *context, IOReturn code, void *sender, IOHIDReportType type,
                     uint32_t reportID, uint8_t *bytes, CFIndex count) {
    Answers *a = context;
    if (code || type!=kIOHIDReportTypeInput || reportID!=17 || count!=20 ||
        bytes[0]!=17) return;
    if (a->direct ? bytes[1]!=255 : (bytes[1]<1 || bytes[1]>6)) return;
    int index=a->direct ? 0 : bytes[1]-1;
    unsigned bit=1u<<index;
    if (bytes[3]==12 && (a->hostQueries & bit) && !(a->hostReplies & bit) &&
        bytes[2]==a->features[index] && bytes[4]<=3 && bytes[5]<bytes[4]) {
        a->channels[index]=bytes[5]+1;
        a->hostReplies |= bit;
        return;
    }
    if (bytes[2] || bytes[3]!=13 || !bytes[4] || bytes[4]==255) return;
    if (!(a->requested & bit) || (a->answered & bit)) return;
    a->features[index]=bytes[4];
    a->answered |= bit;
}

static int useDevice(IOHIDDeviceRef target, int channel, int selected, bool direct, uint8_t channels[6]) {
    if (IOHIDDeviceOpen(target,0)!=kIOReturnSuccess) return -1;
    uint8_t input[128]={0};
    Answers answers={.direct=direct};
    CFRunLoopRef loop=CFRunLoopGetCurrent();
    IOHIDDeviceScheduleWithRunLoop(target,loop,kCFRunLoopDefaultMode);
    IOHIDDeviceRegisterInputReportCallback(target,input,sizeof input,received,&answers);
    bool failed=false;
    unsigned sent=0;
    for (int i=0;i<(direct ? 1 : 6);i++) {
        // A negative selection excludes the device that sent the notification.
        if(!direct && selected && (selected<0 ? -selected==i+1 : selected!=i+1)) continue;
        uint8_t query[20]={17,direct ? 255 : (uint8_t)(i+1),0,13,24,20};
        if(IOHIDDeviceSetReport(target,kIOHIDReportTypeOutput,17,query,20)) failed=true;
        else answers.requested |= 1u<<i;
    }
    CFAbsoluteTime end=CFAbsoluteTimeGetCurrent()+0.25;
    while((sent!=answers.requested || answers.hostQueries!=answers.hostReplies) && CFAbsoluteTimeGetCurrent()<end) {
        CFRunLoopRunInMode(kCFRunLoopDefaultMode,0.01,true);
        for(int i=0;i<6;i++) {
            unsigned bit=1u<<i;
            if(!(answers.answered & bit) || (sent & bit)) continue;
            sent |= bit;
            if(!channel) {
                // Optional getHostInfo on the same connection. Never hold up a switch.
                uint8_t query[20]={17,direct ? 255 : (uint8_t)(i+1),answers.features[i],12};
                if(!IOHIDDeviceSetReport(target,kIOHIDReportTypeOutput,17,query,20))answers.hostQueries |= bit;
                continue;
            }
            uint8_t command[20]={17,direct ? 255 : (uint8_t)(i+1),answers.features[i],29,(uint8_t)(channel-1)};
            if(IOHIDDeviceSetReport(target,kIOHIDReportTypeOutput,17,command,20))failed=true;
        }
    }
    IOHIDDeviceRegisterInputReportCallback(target,input,sizeof input,NULL,NULL);
    IOHIDDeviceUnscheduleFromRunLoop(target,loop,kCFRunLoopDefaultMode);
    IOHIDDeviceClose(target,0);
    memcpy(channels,answers.channels,sizeof answers.channels);
    return failed ? -3 : (int)sent;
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

typedef int (*SendDevice)(IOHIDDeviceRef,int,int,bool,uint8_t *);
static int dispatchDevices(int channel, int family, int selected, IOHIDDeviceRef *paired, int pairedCount,
                           IOHIDDeviceRef target, SendDevice send, DeviceReport report, void *context) {
    int result=0;
    bool partial=false;
    for(int i=0;i<pairedCount;i++) {
        uint8_t channels[6]={0};
        int value=send(paired[i],channel,0,true,channels);
        if(value<0 || (channel && !value))partial=true;
        if(value<=0)continue;
        result+=value;
        if(report) {
            char name[256]={0};
            CFTypeRef product=IOHIDDeviceGetProperty(paired[i],CFSTR(kIOHIDProductKey));
            if(product && CFGetTypeID(product)==CFStringGetTypeID() &&
               !CFStringGetCString((CFStringRef)product,name,sizeof name,kCFStringEncodingUTF8)) name[0]=0;
            report(context,name[0]?name:"Logitech device","Bluetooth",0,value,channels[0]);
        }
    }
    if(target) {
        uint8_t channels[6]={0};
        int slots=send(target,channel,family==4 && selected>=0 ? 0 : selected,false,channels);
        if(slots<0 || (channel && !slots && result))partial=true;
        if(report && slots>0) {
            int pid=property(target,CFSTR(kIOHIDProductIDKey));
            const char *type=(pid==0xc548 || pid==0xc547)?"Bolt":"Unifying";
            for(int i=1;i<=6;i++)
                if(slots & (1<<(i-1)))report(context,"Receiver",type,i,slots,channels[i-1]);
        }
        result=family==4 ? combineResults(result,slots) : slots;
    }
    return partial ? -3 : result;
}

static uint64_t deviceID(IOHIDDeviceRef device) {
    uint64_t service=0;
    IORegistryEntryGetRegistryEntryID(IOHIDDeviceGetService(device), &service);
    return service;
}

static int enumerate(int channel, int family, int selected, DeviceReport report, void *context,
                     uint64_t origin, int sourceSlot, IOHIDDeviceRef *paired, int *watchCount) {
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
    IOHIDDeviceRef target=NULL;
    int pairedCount=0;
    if (!devices || CFSetGetCount(devices)>128) goto done;
    const void *list[128];
    CFSetGetValues(devices,list);
    for(CFIndex i=0;i<CFSetGetCount(devices);i++) {
        IOHIDDeviceRef device=(IOHIDDeviceRef)list[i];
        int pid=property(device,CFSTR(kIOHIDProductIDKey));
        if (property(device,CFSTR(kIOHIDVendorIDKey))!=vendor) continue;
        if (origin && deviceID(device)==origin) {
            if(sourceSlot==255) continue;
            selected=-sourceSlot;
        }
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
    if(watchCount) {
        if(target) paired[pairedCount++]=target;
        for(int i=0;i<pairedCount;i++) CFRetain(paired[i]);
        *watchCount=pairedCount;
        result=0;
    } else result=dispatchDevices(channel,family,selected,paired,pairedCount,target,useDevice,report,context);
done:
    if(devices) CFRelease(devices);
    CFRelease(manager);
    return result;
}

int32_t lunifier_receiver(int32_t channel, int32_t family, int32_t selected, DeviceReport report,
                          void *context, uint64_t origin, int32_t sourceSlot) {
    if(channel<0 || channel>3 || family<0 || family>4 || selected<0 || selected>6) return -1;
    if(origin && sourceSlot!=255 && (sourceSlot<1 || sourceSlot>6)) return -1;
    IOHIDDeviceRef paired[128];
    return enumerate(channel,family,selected,report,context,origin,sourceSlot,paired,NULL);
}

#include "EasySwitch.h"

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
