#import "Radio.h"
#import <IOBluetooth/IOBluetooth.h>

@interface Radio () <IOBluetoothRFCOMMChannelDelegate>
@property(strong) IOBluetoothRFCOMMChannel *channel;
@property(strong) IOBluetoothDevice *device;
@property(strong) NSMutableData *input;
@property(strong) NSData *output;
@property NSUInteger offset;
@property(strong) NSData *queued;
@end

@implementation Radio
- (NSDictionary<NSString *, NSString *> *)pairedNames {
    NSMutableDictionary *names = [NSMutableDictionary dictionary];
    for (IOBluetoothDevice *device in [IOBluetoothDevice pairedDevices]) {
        NSString *mac = [device.addressString.uppercaseString stringByReplacingOccurrencesOfString:@"-" withString:@":"];
        if (mac && device.isPaired) names[mac] = device.name ?: mac;
    }
    return names;
}
- (NSString *)localAddress {
    return [[[IOBluetoothHostController defaultController] addressAsString] stringByReplacingOccurrencesOfString:@"-" withString:@":"] ?: @"";
}

- (BOOL)trusted {
    return self.device && self.device.isPaired && self.device.isConnected &&
           self.device.getEncryptionMode != 0 && self.channel.isOpen &&
           [self.channel.getDevice isEqual:self.device];
}

- (void)disconnect {
    IOBluetoothRFCOMMChannel *old = self.channel;
    self.channel = nil;
    [old setDelegate:nil];
    [old closeChannel];
    self.device = nil;
    self.input = nil;
    self.queued = nil;
    self.output = nil;
}

- (void)fail:(NSString *)reason {
    [self disconnect];
    if (self.state) self.state(NO, reason);
}

- (void)connectAddress:(NSString *)address port:(int)port {
    [self disconnect];
    if (port < 1 || port > 30) { [self fail:@"Choose a port from 1 to 30."]; return; }
    self.device = [IOBluetoothDevice deviceWithAddressString:address];
    if (!self.device.isPaired) { [self fail:@"Pair the computers in Bluetooth settings first."]; return; }
    IOBluetoothRFCOMMChannel *channel = nil;
    IOReturn code = [self.device openRFCOMMChannelAsync:&channel withChannelID:port delegate:self];
    if (code != kIOReturnSuccess || !channel) { [self fail:@"Check the other computer’s Bluetooth settings and port."]; return; }
    self.channel = channel;
    self.input = [NSMutableData data];
    __weak Radio *weakSelf = self;
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 12*NSEC_PER_SEC), dispatch_get_main_queue(), ^{
        Radio *radio = weakSelf;
        if (radio.channel == channel && !channel.isOpen) [radio fail:@"Connection timed out. Check the other computer."];
    });
}

- (void)rfcommChannelOpenComplete:(IOBluetoothRFCOMMChannel *)channel status:(IOReturn)status {
    if (channel != self.channel) return;
    if (status || !self.trusted) { [self fail:@"A paired, encrypted connection is required."]; return; }
    if (self.state) self.state(YES, @"Connected");
}

- (void)rfcommChannelClosed:(IOBluetoothRFCOMMChannel *)channel {
    if (channel == self.channel) [self fail:@"Disconnected."];
}

- (void)rfcommChannelData:(IOBluetoothRFCOMMChannel *)channel data:(void *)data length:(size_t)length {
    if (channel != self.channel) return;
    if (!self.trusted) { [self fail:@"Bluetooth connection changed."]; return; }
    const uint8_t *bytes = data;
    for (size_t i=0; i<length && channel==self.channel; i++) {
        if (bytes[i]=='\n') {
            NSData *line = [self.input copy];
            self.input.length = 0;
            if (self.received) self.received(line);
        } else {
            if (self.input.length >= 65536) { [self fail:@"Unexpected Bluetooth message."]; return; }
            [self.input appendBytes:bytes+i length:1];
        }
    }
}

- (void)writeNext {
    if (!self.trusted) { [self fail:@"Bluetooth connection changed."]; return; }
    NSUInteger size = MIN(self.output.length-self.offset, self.channel.getMTU);
    void *bytes = (uint8_t *)self.output.bytes+self.offset;
    self.offset += size;
    if (!size || [self.channel writeAsync:bytes length:(UInt16)size refcon:NULL])
        [self fail:@"Bluetooth transfer failed."];
}

- (void)rfcommChannelWriteComplete:(IOBluetoothRFCOMMChannel *)channel refcon:(void *)refcon status:(IOReturn)status {
    if (channel != self.channel || !self.output) return;
    if (status) { [self fail:@"Bluetooth transfer failed."]; return; }
    if (self.offset < self.output.length) [self writeNext];
    else {
        self.output = nil;
        NSData *next = self.queued;
        self.queued = nil;
        if (next) [self sendFrame:next];
    }
}

- (void)sendFrame:(NSData *)frame {
    if (!self.channel || frame.length > 65536) return;
    if (self.output) {
        // A peer can answer a probe before the previous write callback arrives.
        if (self.queued) { [self fail:@"Bluetooth connection is busy."]; return; }
        self.queued = frame;
        return;
    }
    self.output = frame;
    self.offset = 0;
    [self writeNext];
}
@end
