#include <assert.h>
#include "../../src/apple/Receiver.c"

static int tried;
static int simulate(IOHIDDeviceRef device,int channel,int slot,bool direct,uint8_t *channels) {
    int index=(int)(uintptr_t)device;
    tried |= 1<<index;
    return index==1 ? 0 : 1;
}
static int clicks;
static void click(int32_t generation,uint64_t id,int32_t slot,int32_t target) {
    assert(slot==3 && id==55 && target==-1);
    clicks++;
}
int main(void) {
    KeyPort mouse={.id=55,.generation=lunifier_reset_watch(),.options=2,.press=click};
    mouse.routes[2]=(Route){.keys=11,.mask=8};
    uint8_t held[20]={17,3,11,0,0,208}, up[20]={17,3,11,0};
    for(int i=0;i<2;i++) keyReport(&mouse,0,NULL,kIOHIDReportTypeInput,17,held,20);
    assert(!clicks);
    for(int i=0;i<2;i++) keyReport(&mouse,0,NULL,kIOHIDReportTypeInput,17,up,20);
    assert(clicks==1);
    Route route={.host=9,.keys=10,.mask=7};
    uint8_t press[20]={17,1,10,32,0,211,1};
    assert(hostEvent(&route,press)==3);
    press[6]=0;
    assert(hostEvent(&route,press)==0);
    uint8_t announcement[20]={17,1,9,0,1,0};
    assert(hostEvent(&route,announcement)==1);
    announcement[5]=1;
    assert(hostEvent(&route,announcement)==0);
    IOHIDDeviceRef pair[]={(IOHIDDeviceRef)1,(IOHIDDeviceRef)2};
    for(int order=0;order<2;order++) {
        tried=0;
        assert(dispatchDevices(2,4,0,pair,2,(IOHIDDeviceRef)3,simulate,NULL,NULL)==-3);
        assert(tried==14);
        pair[0]=(IOHIDDeviceRef)2;
        pair[1]=(IOHIDDeviceRef)1;
    }
    assert(dispatchDevices(2,4,0,pair,1,(IOHIDDeviceRef)3,simulate,NULL,NULL)==2);
    for (int i=0;i<7;i++) {
        uint8_t slot=i==0 ? 255 : i;
        Answers answer={.direct=i==0,.requested=i==0 ? 1u : 1u<<(i-1)};
        uint8_t reply[20]={17,slot,0,13,8};
        received(&answer,0,NULL,kIOHIDReportTypeInput,17,reply,19);
        assert(!answer.answered);
        reply[1]=0;
        received(&answer,0,NULL,kIOHIDReportTypeInput,17,reply,20);
        assert(!answer.answered);
        reply[1]=slot;
        reply[4]=255;
        received(&answer,0,NULL,kIOHIDReportTypeInput,17,reply,20);
        assert(!answer.answered);
        reply[4]=8;
        received(&answer,0,NULL,kIOHIDReportTypeInput,17,reply,20);
        int index=i==0 ? 0 : i-1;
        assert(answer.features[index]==8);
        answer.hostQueries=answer.requested;
        reply[2]=8; reply[3]=12; reply[4]=3; reply[5]=3;
        received(&answer,0,NULL,kIOHIDReportTypeInput,17,reply,20);
        assert(answer.channels[index]==0);
        reply[5]=0;
        received(&answer,0,NULL,kIOHIDReportTypeInput,17,reply,20);
        assert(answer.channels[index]==1);
    }
    assert(combineResults(2, 0x21)==4);
    assert(combineResults(1, 0)==1);
    assert(combineResults(0, 0x3f)==6);
    assert(combineResults(2, -1)<0);
    assert(combineResults(-3, 1)<0);
    return 0;
}
