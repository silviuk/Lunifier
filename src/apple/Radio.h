#import <Foundation/Foundation.h>

NS_ASSUME_NONNULL_BEGIN
@interface Radio : NSObject
@property(copy,nullable) void (^received)(NSData *);
@property(copy,nullable) void (^state)(BOOL, NSString *);
- (void)connectAddress:(NSString *)address port:(int)port NS_SWIFT_NAME(connect(_:port:));
- (void)disconnect;
- (void)sendFrame:(NSData *)frame NS_SWIFT_NAME(send(_:));
- (NSDictionary<NSString *, NSString *> *)pairedNames NS_SWIFT_NAME(pairedNames());
- (NSString *)localAddress NS_SWIFT_NAME(localAddress());
@end
NS_ASSUME_NONNULL_END
