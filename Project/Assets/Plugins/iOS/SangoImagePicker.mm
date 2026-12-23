#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>

#if __has_include(<PhotosUI/PhotosUI.h>)
#import <PhotosUI/PhotosUI.h>
#endif

extern "C" void UnitySendMessage(const char* obj, const char* method, const char* msg);
extern "C" UIViewController* UnityGetGLViewController(void);

static const CGFloat kSangoMaxImageDimension = 2048.0;

static UIImage* SangoNormalizeAndResizeImage(UIImage* image) {
    if (!image) return nil;
    CGSize srcSize = image.size;
    if (srcSize.width <= 0 || srcSize.height <= 0) return image;

    CGFloat maxEdge = MAX(srcSize.width, srcSize.height);
    CGFloat scale = maxEdge > kSangoMaxImageDimension ? (kSangoMaxImageDimension / maxEdge) : 1.0;
    CGSize targetSize = CGSizeMake(MAX(1.0, round(srcSize.width * scale)), MAX(1.0, round(srcSize.height * scale)));

    if (scale >= 1.0 && image.imageOrientation == UIImageOrientationUp) {
        return image;
    }

    UIGraphicsImageRendererFormat* format = [UIGraphicsImageRendererFormat defaultFormat];
    format.scale = 1.0;
    format.opaque = NO;
    UIGraphicsImageRenderer* renderer = [[UIGraphicsImageRenderer alloc] initWithSize:targetSize format:format];
    UIImage* normalized = [renderer imageWithActions:^(UIGraphicsImageRendererContext* _Nonnull rendererContext) {
        [image drawInRect:CGRectMake(0, 0, targetSize.width, targetSize.height)];
    }];
    return normalized ?: image;
}

static void SangoSendMainMessage(NSString* goName, const char* method, const char* msg) {
    NSString* safeMsg = msg ? [NSString stringWithUTF8String:msg] : @"";
    dispatch_async(dispatch_get_main_queue(), ^{
        UnitySendMessage([goName UTF8String], method, [safeMsg UTF8String]);
    });
}

static void SangoFinishWithImage(UIImage* image, NSString* outputPath, NSString* callbackGoName) {
    if (!image) {
        SangoSendMainMessage(callbackGoName, "OnImagePickError", "无法读取所选图片");
        return;
    }
    dispatch_async(dispatch_get_global_queue(DISPATCH_QUEUE_PRIORITY_DEFAULT, 0), ^{
        @autoreleasepool {
            UIImage* normalized = SangoNormalizeAndResizeImage(image);
            NSData* pngData = UIImagePNGRepresentation(normalized);
            if (!pngData) {
                SangoSendMainMessage(callbackGoName, "OnImagePickError", "图片编码为 PNG 失败");
                return;
            }
            NSString* dir = [outputPath stringByDeletingLastPathComponent];
            if (dir.length > 0) {
                [[NSFileManager defaultManager] createDirectoryAtPath:dir withIntermediateDirectories:YES attributes:nil error:nil];
            }
            NSError* writeError = nil;
            BOOL ok = [pngData writeToFile:outputPath options:NSDataWritingAtomic error:&writeError];
            if (!ok) {
                const char* msg = writeError ? [[writeError localizedDescription] UTF8String] : "保存临时图片失败";
                SangoSendMainMessage(callbackGoName, "OnImagePickError", msg);
                return;
            }
            SangoSendMainMessage(callbackGoName, "OnImagePicked", [outputPath UTF8String]);
        }
    });
}

@interface SangoImagePickerDelegate : NSObject <UINavigationControllerDelegate, UIImagePickerControllerDelegate
#if __has_include(<PhotosUI/PhotosUI.h>)
    , PHPickerViewControllerDelegate
#endif
>
@property (nonatomic, copy) NSString* outputPath;
@property (nonatomic, copy) NSString* callbackGoName;
@end

static SangoImagePickerDelegate* gActivePickerDelegate = nil;

@implementation SangoImagePickerDelegate

#if __has_include(<PhotosUI/PhotosUI.h>)
- (void)picker:(PHPickerViewController*)picker didFinishPicking:(NSArray<PHPickerResult*>*)results API_AVAILABLE(ios(14.0)) {
    NSString* dstPath = [self.outputPath copy];
    NSString* goName = [self.callbackGoName copy];
    [picker dismissViewControllerAnimated:YES completion:nil];
    gActivePickerDelegate = nil;

    if (!results || results.count == 0) {
        UnitySendMessage([goName UTF8String], "OnImagePickCancelled", "");
        return;
    }
    NSItemProvider* provider = results.firstObject.itemProvider;
    if (![provider canLoadObjectOfClass:[UIImage class]]) {
        UnitySendMessage([goName UTF8String], "OnImagePickError", "所选项目不是受支持的图片");
        return;
    }
    [provider loadObjectOfClass:[UIImage class] completionHandler:^(__kindof id<NSItemProviderReading> object, NSError* error) {
        dispatch_async(dispatch_get_main_queue(), ^{
            if (error || ![object isKindOfClass:[UIImage class]]) {
                const char* msg = error ? [[error localizedDescription] UTF8String] : "加载图片失败";
                UnitySendMessage([goName UTF8String], "OnImagePickError", msg);
                return;
            }
            SangoFinishWithImage((UIImage*)object, dstPath, goName);
        });
    }];
}
#endif

- (void)imagePickerController:(UIImagePickerController*)picker didFinishPickingMediaWithInfo:(NSDictionary<UIImagePickerControllerInfoKey, id>*)info {
    NSString* dstPath = [self.outputPath copy];
    NSString* goName = [self.callbackGoName copy];
    UIImage* image = info[UIImagePickerControllerOriginalImage];
    [picker dismissViewControllerAnimated:YES completion:^{
        gActivePickerDelegate = nil;
        SangoFinishWithImage(image, dstPath, goName);
    }];
}

- (void)imagePickerControllerDidCancel:(UIImagePickerController*)picker {
    NSString* goName = [self.callbackGoName copy];
    [picker dismissViewControllerAnimated:YES completion:^{
        gActivePickerDelegate = nil;
        UnitySendMessage([goName UTF8String], "OnImagePickCancelled", "");
    }];
}

@end

extern "C" void SangoPickImage(const char* outputPath, const char* callbackGoName) {
    NSString* dstPath = outputPath ? [NSString stringWithUTF8String:outputPath] : @"";
    NSString* goName = callbackGoName ? [NSString stringWithUTF8String:callbackGoName] : @"";
    if (dstPath.length == 0 || goName.length == 0) {
        if (goName.length > 0) {
            UnitySendMessage([goName UTF8String], "OnImagePickError", "参数无效");
        }
        return;
    }

    dispatch_async(dispatch_get_main_queue(), ^{
        UIViewController* rootVC = UnityGetGLViewController();
        if (!rootVC) {
            UnitySendMessage([goName UTF8String], "OnImagePickError", "无法获取根视图控制器");
            return;
        }

        SangoImagePickerDelegate* delegate = [[SangoImagePickerDelegate alloc] init];
        delegate.outputPath = dstPath;
        delegate.callbackGoName = goName;
        gActivePickerDelegate = delegate;

#if __has_include(<PhotosUI/PhotosUI.h>)
        if (@available(iOS 14.0, *)) {
            PHPickerConfiguration* config = [[PHPickerConfiguration alloc] init];
            config.selectionLimit = 1;
            config.filter = [PHPickerFilter imagesFilter];
            PHPickerViewController* picker = [[PHPickerViewController alloc] initWithConfiguration:config];
            picker.delegate = delegate;
            [rootVC presentViewController:picker animated:YES completion:nil];
            return;
        }
#endif
        UIImagePickerController* picker = [[UIImagePickerController alloc] init];
        picker.sourceType = UIImagePickerControllerSourceTypePhotoLibrary;
        picker.delegate = delegate;
        [rootVC presentViewController:picker animated:YES completion:nil];
    });
}
