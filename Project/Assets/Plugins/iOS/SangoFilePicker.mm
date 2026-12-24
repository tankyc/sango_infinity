#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>

#if __has_include(<UniformTypeIdentifiers/UniformTypeIdentifiers.h>)
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>
#endif

extern "C" void UnitySendMessage(const char* obj, const char* method, const char* msg);
extern "C" UIViewController* UnityGetGLViewController(void);

static NSURL* gActiveSecurityScopedUrl = nil;
static BOOL gSecurityScopedActive = NO;

static void SangoReleaseSecurityScopedUrlInternal(void) {
    if (gActiveSecurityScopedUrl != nil && gSecurityScopedActive) {
        [gActiveSecurityScopedUrl stopAccessingSecurityScopedResource];
    }
    gActiveSecurityScopedUrl = nil;
    gSecurityScopedActive = NO;
}

extern "C" void SangoReleasePickedFile(void) {
    dispatch_async(dispatch_get_main_queue(), ^{
        SangoReleaseSecurityScopedUrlInternal();
    });
}

@interface SangoFilePickerDelegate : NSObject <UIDocumentPickerDelegate>
@property (nonatomic, copy) NSString* callbackGoName;
@end

static SangoFilePickerDelegate* gActiveFilePickerDelegate = nil;

@implementation SangoFilePickerDelegate

- (void)documentPicker:(UIDocumentPickerViewController*)controller didPickDocumentsAtURLs:(NSArray<NSURL*>*)urls {
    NSString* goName = [self.callbackGoName copy];
    gActiveFilePickerDelegate = nil;

    if (!urls || urls.count == 0) {
        UnitySendMessage([goName UTF8String], "OnFilePickCancelled", "");
        return;
    }

    SangoReleaseSecurityScopedUrlInternal();

    NSURL* srcUrl = urls.firstObject;
    BOOL scoped = [srcUrl startAccessingSecurityScopedResource];
    gActiveSecurityScopedUrl = srcUrl;
    gSecurityScopedActive = scoped;

    NSString* path = [srcUrl path];
    if (!path || path.length == 0) {
        SangoReleaseSecurityScopedUrlInternal();
        UnitySendMessage([goName UTF8String], "OnFilePickError", "无法获取所选文件路径");
        return;
    }

    if (![[NSFileManager defaultManager] isReadableFileAtPath:path]) {
        SangoReleaseSecurityScopedUrlInternal();
        UnitySendMessage([goName UTF8String], "OnFilePickError", "所选文件不可读（若位于 iCloud 云盘，请先下载到本地后重试）");
        return;
    }

    // 零拷贝原地返回：由 C# 侧直接流式解压，完成后调用 SangoReleasePickedFile() 释放安全作用域
    UnitySendMessage([goName UTF8String], "OnFilePicked", [path UTF8String]);
}

- (void)documentPickerWasCancelled:(UIDocumentPickerViewController*)controller {
    NSString* goName = [self.callbackGoName copy];
    gActiveFilePickerDelegate = nil;
    UnitySendMessage([goName UTF8String], "OnFilePickCancelled", "");
}

@end

enum class SangoDocumentKind { Zip, Json, Log };

static void SangoPickDocument(const char* callbackGoName, SangoDocumentKind kind) {
    NSString* goName = callbackGoName ? [NSString stringWithUTF8String:callbackGoName] : @"";
    if (goName.length == 0) {
        return;
    }

    dispatch_async(dispatch_get_main_queue(), ^{
        SangoReleaseSecurityScopedUrlInternal();

        UIViewController* rootVC = UnityGetGLViewController();
        if (!rootVC) {
            UnitySendMessage([goName UTF8String], "OnFilePickError", "无法获取根视图控制器");
            return;
        }

        SangoFilePickerDelegate* delegate = [[SangoFilePickerDelegate alloc] init];
        delegate.callbackGoName = goName;
        gActiveFilePickerDelegate = delegate;

        UIDocumentPickerViewController* picker = nil;
#if __has_include(<UniformTypeIdentifiers/UniformTypeIdentifiers.h>)
        if (@available(iOS 14.0, *)) {
            UTType* type = kind == SangoDocumentKind::Log ? UTTypePlainText :
                kind == SangoDocumentKind::Json ? UTTypeJSON : UTTypeZIP;
            picker = [[UIDocumentPickerViewController alloc] initForOpeningContentTypes:@[type] asCopy:NO];
        }
#endif
        if (!picker) {
            NSArray<NSString*>* types = kind == SangoDocumentKind::Log ? @[@"public.plain-text"] :
                kind == SangoDocumentKind::Json ? @[@"public.json"] : @[@"public.zip-archive", @"com.pkware.zip-archive"];
            picker = [[UIDocumentPickerViewController alloc] initWithDocumentTypes:types inMode:UIDocumentPickerModeOpen];
        }
        picker.delegate = delegate;
        picker.allowsMultipleSelection = NO;
        [rootVC presentViewController:picker animated:YES completion:nil];
    });
}

extern "C" void SangoPickZipFile(const char* callbackGoName) {
    SangoPickDocument(callbackGoName, SangoDocumentKind::Zip);
}

extern "C" void SangoPickJsonFile(const char* callbackGoName) {
    SangoPickDocument(callbackGoName, SangoDocumentKind::Json);
}

extern "C" void SangoPickLogFile(const char* callbackGoName) {
    SangoPickDocument(callbackGoName, SangoDocumentKind::Log);
}
