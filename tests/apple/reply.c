#include <assert.h>
#include "../../src/apple/Receiver.c"

static int tried;
static int simulate(IOHIDDeviceRef device,int channel,int slot,bool direct) {
    int index=(int)(uintptr_t)device;
    tried |= 1<<index;
    return index==1 ? 0 : 1;
}
int main(void) {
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
        assert(answer.features[i==0 ? 0 : i-1]==8);
    }
    assert(combineResults(2, 0x21)==4);
    assert(combineResults(1, 0)==1);
    assert(combineResults(0, 0x3f)==6);
    assert(combineResults(2, -1)<0);
    assert(combineResults(-3, 1)<0);
    return 0;
}
