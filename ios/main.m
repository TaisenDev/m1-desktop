#import <UIKit/UIKit.h>
#import <AVFoundation/AVFoundation.h>
#include <arpa/inet.h>
#include <unistd.h>
#include <netinet/tcp.h>

static BOOL receiveBytes(int fd, void *buffer, size_t count) {
    return recv(fd, buffer, count, MSG_WAITALL) == (ssize_t)count;
}

@interface Viewer : UIViewController <UIScrollViewDelegate>
@property(nonatomic,strong) UIScrollView *viewport;
@property(nonatomic,strong) UIView *canvas;
@property(nonatomic,strong) AVSampleBufferDisplayLayer *screen;
@end

@implementation Viewer
- (BOOL)prefersStatusBarHidden { return YES; }
- (void)viewDidLoad {
    [super viewDidLoad];
    self.view.backgroundColor = UIColor.blackColor;
    UILabel *title = [[UILabel alloc] initWithFrame:self.view.bounds];
    title.autoresizingMask = UIViewAutoresizingFlexibleWidth | UIViewAutoresizingFlexibleHeight;
    title.textAlignment = NSTextAlignmentCenter;
    title.textColor = [UIColor colorWithRed:0.26 green:1 blue:0.78 alpha:1];
    title.font = [UIFont boldSystemFontOfSize:28];
    title.text = @"m1   /   Waiting for USB";
    [self.view addSubview:title];
    self.screen = [AVSampleBufferDisplayLayer layer];
    self.viewport = [[UIScrollView alloc] initWithFrame:self.view.bounds];
    self.viewport.delegate = self;
    self.viewport.minimumZoomScale = 1;
    self.viewport.maximumZoomScale = 4;
    self.viewport.bounces = NO;
    self.viewport.bouncesZoom = NO;
    self.viewport.showsHorizontalScrollIndicator = NO;
    self.viewport.showsVerticalScrollIndicator = NO;
    [self.view addSubview:self.viewport];
    self.canvas = [[UIView alloc] initWithFrame:self.view.bounds];
    [self.viewport addSubview:self.canvas];
    self.viewport.contentSize = self.canvas.bounds.size;
    [self.canvas.layer addSublayer:self.screen];
    UIApplication.sharedApplication.idleTimerDisabled = YES;
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
        [self listenUSB];
    });
}
- (UIView *)viewForZoomingInScrollView:(UIScrollView *)scrollView {
    return self.canvas;
}

- (void)viewDidLayoutSubviews {
    [super viewDidLayoutSubviews];
    CGRect bounds = self.view.bounds;
    self.viewport.frame = bounds;
    if (!CGSizeEqualToSize(self.canvas.bounds.size, bounds.size)) {
        self.viewport.zoomScale = 1;
        self.canvas.frame = bounds;
        self.viewport.contentSize = bounds.size;
    }
    self.screen.frame = self.canvas.bounds;
}

- (void)listenUSB {
    int server = socket(AF_INET, SOCK_STREAM, 0);
    int yes = 1;
    setsockopt(server, SOL_SOCKET, SO_REUSEADDR, &yes, sizeof(yes));
    struct sockaddr_in address = {0};
    address.sin_family = AF_INET;
    address.sin_port = htons(48321);
    address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    if (bind(server, (struct sockaddr *)&address, sizeof(address)) || listen(server, 1)) {
        close(server);
        return;
    }
    for (;;) {
        int client = accept(server, NULL, NULL);
        if (client < 0) break;
        @autoreleasepool {
            setsockopt(client, SOL_SOCKET, SO_NOSIGPIPE, &yes, sizeof(yes));
            setsockopt(client, IPPROTO_TCP, TCP_NODELAY, &yes, sizeof(yes));
            send(client, "M1V1", 4, 0);
            [self play:client];
            close(client);
            [self.screen flushAndRemoveImage];
        }
    }
    close(server);
}

- (void)play:(int)client {
    CMVideoFormatDescriptionRef format = NULL;
    int64_t index = 0;
    uint32_t length;
    while (receiveBytes(client, &length, 4)) {
        @autoreleasepool {
            if (length < 6 || length > 4194304) break;
            NSMutableData *data = [NSMutableData dataWithLength:length];
            if (!receiveBytes(client, data.mutableBytes, length)) break;
            const uint8_t *bytes = data.bytes;
            // FLV AVC packet: frame type, packet type, composition offset, payload.
            const uint8_t *payload = bytes + 5;
            size_t size = length - 5;
            if (bytes[1] == 0) {
                if (size < 11 || (payload[5] & 31) != 1 || (payload[4] & 3) != 3) break;
                size_t sps = payload[6] * 256 + payload[7];
                if (11 + sps > size || payload[8+sps] != 1) break;
                size_t pps = payload[9+sps] * 256 + payload[10+sps];
                if (11 + sps + pps > size) break;
                const uint8_t *sets[] = {payload+8, payload+11+sps};
                size_t sizes[] = {sps, pps};
                if (format) CFRelease(format);
                format = NULL;
                if (CMVideoFormatDescriptionCreateFromH264ParameterSets(NULL, 2, sets, sizes, 4, &format)) break;
                continue;
            }
            if (!format || bytes[1] != 1) continue;
            if (self.screen.status == AVQueuedSampleBufferRenderingStatusFailed) [self.screen flush];
            CMBlockBufferRef block = NULL;
            if (CMBlockBufferCreateWithMemoryBlock(NULL, NULL, size, NULL, NULL, 0, size, 0, &block)) break;
            OSStatus error = CMBlockBufferReplaceDataBytes(payload, block, 0, size);
            CMSampleBufferRef sample = NULL;
            CMSampleTimingInfo timing = {kCMTimeInvalid, CMTimeMake(index++, 60), kCMTimeInvalid};
            if (!error) error = CMSampleBufferCreateReady(NULL, block, format, 1, 1, &timing, 1, &size, &sample);
            CFRelease(block);
            if (error) break;
            NSArray *attachments = (__bridge NSArray *)CMSampleBufferGetSampleAttachmentsArray(sample, YES);
            NSMutableDictionary *flags = attachments.firstObject;
            flags[(__bridge NSString *)kCMSampleAttachmentKey_DisplayImmediately] = @YES;
            BOOL feedback = bytes[2] == 'M' && bytes[3] == '1';
            if (feedback) {
                // Backpressure lets the sender pause capture during decoder stalls.
                for (int retry = 0; retry < 40 && !self.screen.readyForMoreMediaData; retry++)
                    usleep(2000);
            }
            [self.screen enqueueSampleBuffer:sample];
            CFRelease(sample);
            if (feedback && send(client, bytes + 4, 1, 0) != 1) break;
        }
    }
    if (format) CFRelease(format);
}
@end

@interface App : UIResponder <UIApplicationDelegate>
@property(nonatomic,strong) UIWindow *window;
@end
@implementation App
- (BOOL)application:(UIApplication *)app didFinishLaunchingWithOptions:(NSDictionary *)options {
    self.window = [[UIWindow alloc] initWithFrame:UIScreen.mainScreen.bounds];
    self.window.rootViewController = [Viewer new];
    [self.window makeKeyAndVisible];
    return YES;
}
@end
int main(int argc, char **argv) {
    @autoreleasepool {
        return UIApplicationMain(argc, argv, nil, NSStringFromClass(App.class));
    }
}
