#include <stdint.h>
typedef void (*DeviceReport)(void *, const char *, const char *, int32_t, int32_t, int32_t);
int32_t lunifier_receiver(int32_t channel, int32_t family, int32_t selected, DeviceReport report, void *context,
                          uint64_t origin, int32_t sourceSlot);
typedef void (*HostPress)(int32_t, uint64_t, int32_t, int32_t);
int32_t lunifier_reset_watch(void);
void lunifier_watch(int32_t generation, int32_t family, int32_t options, HostPress press);

int32_t lunifier_keys(int32_t enabled);
int32_t lunifier_pending(void);
