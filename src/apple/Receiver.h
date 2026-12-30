#include <stdint.h>
typedef void (*DeviceReport)(void *, const char *, const char *, int32_t, int32_t);
int32_t lunifier_receiver(int32_t channel, int32_t family, int32_t selected, DeviceReport report, void *context);

int32_t lunifier_keys(int32_t enabled);
int32_t lunifier_pending(void);
