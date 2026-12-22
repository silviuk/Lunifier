#include <assert.h>
#include "../../src/apple/Receiver.c"

int main(void) {
    for (int i=0;i<7;i++) {
        uint8_t slot=i==0 ? 255 : i;
        Answer answer={slot,0};
        uint8_t reply[20]={17,slot,0,13,8};
        received(&answer,0,NULL,kIOHIDReportTypeInput,17,reply,19);
        assert(!answer.feature);
        reply[1]=0;
        received(&answer,0,NULL,kIOHIDReportTypeInput,17,reply,20);
        assert(!answer.feature);
        reply[1]=slot;
        reply[4]=255;
        received(&answer,0,NULL,kIOHIDReportTypeInput,17,reply,20);
        assert(!answer.feature);
        reply[4]=8;
        received(&answer,0,NULL,kIOHIDReportTypeInput,17,reply,20);
        assert(answer.feature==8);
    }
    return 0;
}
