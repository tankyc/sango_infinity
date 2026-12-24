package com.sango.picker;

import android.app.Activity;
import android.app.Fragment;
import android.app.FragmentManager;
import android.app.FragmentTransaction;
import android.content.ContentResolver;
import android.content.Intent;
import android.content.res.AssetFileDescriptor;
import android.database.Cursor;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.provider.OpenableColumns;

import java.io.BufferedInputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.FilterInputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.Charset;
import java.util.zip.ZipEntry;
import java.util.zip.ZipInputStream;

public final class SangoFilePicker {
    private static final int COPY_BUFFER_SIZE = 64 * 1024;
    private static final long PROGRESS_INTERVAL_MS = 80L;
    private static final float PROGRESS_MIN_DELTA = 0.01f;
    private static final String FRAGMENT_TAG = "SangoFilePickerFragment";
    private enum FileKind { ZIP, JSON, LOG }

    public interface Callback {
        void onFilePicked(String path);
        void onCancelled();
        void onError(String message);
    }

    public interface ExtractCallback {
        void onExtractStarted();
        void onProgress(float progress);
        void onExtractComplete(String extractDir);
        void onCancelled();
        void onError(String message);
    }

    private SangoFilePicker() { }

    public static void pickZipFile(final Activity activity, final String outputPath, final Callback callback) {
        pickFile(activity, outputPath, callback, FileKind.ZIP);
    }

    public static void pickJsonFile(final Activity activity, final String outputPath, final Callback callback) {
        pickFile(activity, outputPath, callback, FileKind.JSON);
    }

    public static void pickLogFile(final Activity activity, final String outputPath, final Callback callback) {
        pickFile(activity, outputPath, callback, FileKind.LOG);
    }

    private static void pickFile(Activity activity, String outputPath, Callback callback, FileKind kind) {
        if (activity == null || outputPath == null || callback == null) {
            if (callback != null) callback.onError("参数无效");
            return;
        }
        launchFragment(activity, outputPath, callback, null, kind);
    }

    public static void pickAndExtractZip(final Activity activity, final String extractTargetDir, final ExtractCallback callback) {
        if (activity == null || extractTargetDir == null || callback == null) {
            if (callback != null) callback.onError("参数无效");
            return;
        }
        launchFragment(activity, extractTargetDir, null, callback, FileKind.ZIP);
    }

    private static void launchFragment(final Activity activity, final String targetPath,
                                       final Callback copyCallback, final ExtractCallback extractCallback, final FileKind kind) {
        activity.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                try {
                    FragmentManager fm = activity.getFragmentManager();
                    Fragment old = fm.findFragmentByTag(FRAGMENT_TAG);
                    if (old != null) {
                        fm.beginTransaction().remove(old).commitAllowingStateLoss();
                    }
                    PickerFragment fragment = new PickerFragment();
                    fragment.targetPath = targetPath;
                    fragment.kind = kind;
                    fragment.copyCallback = copyCallback;
                    fragment.extractCallback = extractCallback;
                    FragmentTransaction ft = fm.beginTransaction();
                    ft.add(fragment, FRAGMENT_TAG);
                    ft.commitAllowingStateLoss();
                } catch (Exception e) {
                    String msg = e.getMessage() != null ? e.getMessage() : "启动文件管理器失败";
                    if (extractCallback != null) extractCallback.onError(msg);
                    else if (copyCallback != null) copyCallback.onError(msg);
                }
            }
        });
    }

    public static final class PickerFragment extends Fragment {
        private static final int REQUEST_PICK_DOCUMENT = 0x5A22;

        String targetPath;
        FileKind kind;
        Callback copyCallback;
        ExtractCallback extractCallback;
        private boolean handled;

        @Override
        public void onCreate(Bundle savedInstanceState) {
            super.onCreate(savedInstanceState);
            if (savedInstanceState != null) {
                removeSelf();
                return;
            }
            launchPicker();
        }

        private void launchPicker() {
            Activity activity = getActivity();
            if (activity == null) {
                notifyError("Activity 已销毁");
                return;
            }
            try {
                // 兼容 Android 5.0~15+ 及国产 ROM 下载/QQ/微信目录：
                // 使用 */* + EXTRA_MIME_TYPES，避免将 .zip 标记为 application/octet-stream 时灰显不可选
                String[] mimeTypes = kind == FileKind.LOG ? new String[] {
                    "text/plain", "application/octet-stream"
                } : kind == FileKind.JSON ? new String[] {
                    "application/json", "text/json", "text/plain", "application/octet-stream"
                } : new String[] {
                    "application/zip",
                    "application/x-zip-compressed",
                    "application/octet-stream"
                };

                Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
                intent.addCategory(Intent.CATEGORY_OPENABLE);
                intent.setType("*/*");
                if (Build.VERSION.SDK_INT >= 19) {
                    intent.putExtra(Intent.EXTRA_MIME_TYPES, mimeTypes);
                }

                if (intent.resolveActivity(activity.getPackageManager()) == null) {
                    intent = new Intent(Intent.ACTION_GET_CONTENT);
                    intent.addCategory(Intent.CATEGORY_OPENABLE);
                    intent.setType("*/*");
                    if (Build.VERSION.SDK_INT >= 19) {
                        intent.putExtra(Intent.EXTRA_MIME_TYPES, mimeTypes);
                    }
                    intent = Intent.createChooser(intent, kind == FileKind.LOG ? "选择异常日志 (.txt)" :
                        kind == FileKind.JSON ? "选择城池或剧本 (.json)" : "选择模组压缩包 (.zip)");
                }

                startActivityForResult(intent, REQUEST_PICK_DOCUMENT);
            } catch (Exception e) {
                notifyError(e.getMessage() != null ? e.getMessage() : "无法打开系统文件管理器");
            }
        }

        @Override
        public void onActivityResult(int requestCode, int resultCode, Intent data) {
            super.onActivityResult(requestCode, resultCode, data);
            if (requestCode != REQUEST_PICK_DOCUMENT || handled) return;
            handled = true;

            if (resultCode != Activity.RESULT_OK || data == null || data.getData() == null) {
                notifyCancelled();
                return;
            }

            final Uri uri = data.getData();
            final Activity activity = getActivity();
            if (activity == null) {
                notifyError("Activity 已销毁");
                return;
            }
            final ContentResolver resolver = activity.getApplicationContext().getContentResolver();
            final String dstPath = targetPath;
            final FileKind fileKind = kind;
            final Callback copyCb = copyCallback;
            final ExtractCallback extractCb = extractCallback;
            copyCallback = null;
            extractCallback = null;
            removeSelf();

            if (extractCb != null) {
                extractCb.onExtractStarted();
                new Thread(new Runnable() {
                    @Override
                    public void run() {
                        try {
                            streamExtractZipUri(resolver, uri, dstPath, extractCb);
                            extractCb.onProgress(1f);
                            extractCb.onExtractComplete(dstPath);
                        } catch (Exception e) {
                            deleteRecursively(new File(dstPath));
                            extractCb.onError(e.getMessage() != null ? e.getMessage() : "流式解压模组失败");
                        }
                    }
                }, "SangoZipStreamExtract").start();
            } else if (copyCb != null) {
                new Thread(new Runnable() {
                    @Override
                    public void run() {
                        try {
                            copyUriToFile(resolver, uri, dstPath, fileKind);
                            copyCb.onFilePicked(dstPath);
                        } catch (Exception e) {
                            deleteQuietly(dstPath);
                            copyCb.onError(e.getMessage() != null ? e.getMessage() : "读取所选文件失败");
                        }
                    }
                }, fileKind == FileKind.LOG ? "SangoLogCopy" :
                    fileKind == FileKind.JSON ? "SangoJsonCopy" : "SangoZipCopy").start();
            }
        }

        private void notifyCancelled() {
            removeSelf();
            releasePendingRequest();
        }

        @Override
        public void onDestroy() {
            // Activity 被重建时旧的回调无法传给新 Fragment，避免后续请求一直处于忙碌状态。
            releasePendingRequest();
            super.onDestroy();
        }

        private void releasePendingRequest() {
            Callback copyCb = copyCallback;
            ExtractCallback extractCb = extractCallback;
            copyCallback = null;
            extractCallback = null;
            if (extractCb != null) extractCb.onCancelled();
            else if (copyCb != null) copyCb.onCancelled();
        }

        private void notifyError(String message) {
            Callback copyCb = copyCallback;
            ExtractCallback extractCb = extractCallback;
            copyCallback = null;
            extractCallback = null;
            removeSelf();
            if (extractCb != null) extractCb.onError(message);
            else if (copyCb != null) copyCb.onError(message);
        }

        private void removeSelf() {
            try {
                FragmentManager fm = getFragmentManager();
                if (fm != null) {
                    fm.beginTransaction().remove(this).commitAllowingStateLoss();
                }
            } catch (Exception ignored) { }
        }
    }

    private static final class CountingInputStream extends FilterInputStream {
        volatile long bytesRead;

        CountingInputStream(InputStream in) {
            super(in);
        }

        @Override
        public int read() throws IOException {
            int b = super.read();
            if (b >= 0) bytesRead++;
            return b;
        }

        @Override
        public int read(byte[] b, int off, int len) throws IOException {
            int n = super.read(b, off, len);
            if (n > 0) bytesRead += n;
            return n;
        }

        @Override
        public long skip(long n) throws IOException {
            long skipped = super.skip(n);
            if (skipped > 0) bytesRead += skipped;
            return skipped;
        }
    }

    private static long queryUriSize(ContentResolver resolver, Uri uri) {
        Cursor cursor = null;
        try {
            cursor = resolver.query(uri, new String[] { OpenableColumns.SIZE }, null, null, null);
            if (cursor != null && cursor.moveToFirst()) {
                int idx = cursor.getColumnIndex(OpenableColumns.SIZE);
                if (idx >= 0 && !cursor.isNull(idx)) {
                    long s = cursor.getLong(idx);
                    if (s > 0L) return s;
                }
            }
        } catch (Exception ignored) {
        } finally {
            if (cursor != null) {
                try { cursor.close(); } catch (Exception ignored) { }
            }
        }

        AssetFileDescriptor afd = null;
        try {
            afd = resolver.openAssetFileDescriptor(uri, "r");
            if (afd != null) {
                long len = afd.getLength();
                if (len > 0L) return len;
            }
        } catch (Exception ignored) {
        } finally {
            if (afd != null) {
                try { afd.close(); } catch (Exception ignored) { }
            }
        }
        return -1L;
    }

    private static boolean hasZipHeader(BufferedInputStream bis) throws IOException {
        bis.mark(4);
        int b0 = bis.read();
        int b1 = bis.read();
        int b2 = bis.read();
        int b3 = bis.read();
        bis.reset();
        if (b0 != 'P' || b1 != 'K') return false;
        return (b2 == 3 && b3 == 4) || (b2 == 5 && b3 == 6) || (b2 == 7 && b3 == 8);
    }

    private static boolean isMacOsxMetadataPath(String entryName) {
        if (entryName == null || entryName.length() == 0) return false;
        String[] parts = entryName.split("/");
        for (int i = 0; i < parts.length; i++) {
            if ("__MACOSX".equals(parts[i])) return true;
        }
        return false;
    }

    /**
     * 零临时副本：直接从 ContentResolver InputStream 边读边解压到目标目录，并按源字节数实时节流上报进度。
     */
    private static void streamExtractZipUri(ContentResolver resolver, Uri uri, String targetDirPath, ExtractCallback cb) throws Exception {
        long totalSize = queryUriSize(resolver, uri);

        File targetDir = new File(targetDirPath);
        if (!targetDir.exists() && !targetDir.mkdirs()) {
            throw new Exception("无法创建临时解压目录: " + targetDirPath);
        }

        if (Build.VERSION.SDK_INT >= 24) {
            try {
                extractZipFromUri(resolver, uri, targetDir, totalSize, Charset.forName("UTF-8"), cb);
            } catch (IllegalArgumentException utf8Ex) {
                // 兼容 Windows 旧版压缩工具生成的 GBK/CP936 中文文件名
                deleteRecursively(targetDir);
                if (!targetDir.exists() && !targetDir.mkdirs()) {
                    throw new Exception("无法重建临时解压目录: " + targetDirPath);
                }
                try {
                    extractZipFromUri(resolver, uri, targetDir, totalSize, Charset.forName("GBK"), cb);
                } catch (Exception gbkEx) {
                    throw utf8Ex;
                }
            }
        } else {
            extractZipFromUri(resolver, uri, targetDir, totalSize, null, cb);
        }
    }

    private static float computeProgress(long bytesRead, long totalSize) {
        if (totalSize > 0L) {
            return Math.min(0.99f, (float) bytesRead / (float) totalSize);
        }
        // SAF/云盘未返回文件大小时，使用渐近曲线上报平滑进度
        return (float) Math.min(0.95, 1.0 - Math.exp(-bytesRead / (20.0 * 1024.0 * 1024.0)));
    }

    private static void extractZipFromUri(ContentResolver resolver, Uri uri, File targetDir, long totalSize,
                                          Charset charset, ExtractCallback cb) throws Exception {
        String canonicalRoot = targetDir.getCanonicalPath();
        if (!canonicalRoot.endsWith(File.separator)) {
            canonicalRoot += File.separator;
        }

        InputStream raw = resolver.openInputStream(uri);
        if (raw == null) throw new Exception("无法打开所选文件");

        CountingInputStream counting = new CountingInputStream(raw);
        BufferedInputStream bis = new BufferedInputStream(counting, COPY_BUFFER_SIZE);
        try {
            if (!hasZipHeader(bis)) {
                throw new Exception("所选文件不是有效的 .zip 压缩包（仅支持 .zip 格式）");
            }

            ZipInputStream zis = (charset != null && Build.VERSION.SDK_INT >= 24)
                    ? new ZipInputStream(bis, charset)
                    : new ZipInputStream(bis);
            try {
                byte[] buffer = new byte[COPY_BUFFER_SIZE];
                int entryCount = 0;
                long lastReportTime = 0L;
                float lastReportProgress = -1f;
                long lastUnknownReportBytes = 0L;

                ZipEntry entry;
                while ((entry = zis.getNextEntry()) != null) {
                    entryCount++;
                    String entryName = entry.getName().replace('\\', '/');
                    if (isMacOsxMetadataPath(entryName) || entryName.length() == 0) {
                        zis.closeEntry();
                        continue;
                    }

                    File outFile = new File(targetDir, entryName);
                    String canonicalOut = outFile.getCanonicalPath();
                    String cmpOut = canonicalOut.endsWith(File.separator) ? canonicalOut : (canonicalOut + File.separator);
                    if (!canonicalOut.equals(canonicalRoot.substring(0, canonicalRoot.length() - 1))
                            && !cmpOut.startsWith(canonicalRoot)) {
                        throw new Exception("检测到非法路径(可能的 zip slip 攻击): " + entryName);
                    }

                    if (entry.isDirectory() || entryName.endsWith("/")) {
                        if (!outFile.exists()) outFile.mkdirs();
                    } else {
                        File parent = outFile.getParentFile();
                        if (parent != null && !parent.exists() && !parent.mkdirs()) {
                            throw new Exception("无法创建目录: " + parent.getAbsolutePath());
                        }
                        FileOutputStream fos = new FileOutputStream(outFile);
                        try {
                            int read;
                            while ((read = zis.read(buffer)) != -1) {
                                if (read > 0) {
                                    fos.write(buffer, 0, read);
                                    long now = System.currentTimeMillis();
                                    long curBytes = counting.bytesRead;
                                    if (totalSize > 0L) {
                                        float p = computeProgress(curBytes, totalSize);
                                        if ((now - lastReportTime >= PROGRESS_INTERVAL_MS && p > lastReportProgress)
                                                || p - lastReportProgress >= PROGRESS_MIN_DELTA) {
                                            lastReportTime = now;
                                            lastReportProgress = p;
                                            cb.onProgress(p);
                                        }
                                    } else if (curBytes - lastUnknownReportBytes >= 256L * 1024L
                                            || now - lastReportTime >= PROGRESS_INTERVAL_MS) {
                                        float p = computeProgress(curBytes, totalSize);
                                        lastUnknownReportBytes = curBytes;
                                        lastReportTime = now;
                                        if (p > lastReportProgress) {
                                            lastReportProgress = p;
                                            cb.onProgress(p);
                                        }
                                    }
                                }
                            }
                        } finally {
                            try { fos.close(); } catch (Exception ignored) { }
                        }
                    }

                    zis.closeEntry();
                    long now = System.currentTimeMillis();
                    long curBytes = counting.bytesRead;
                    float p = computeProgress(curBytes, totalSize);
                    if (totalSize > 0L) {
                        if (now - lastReportTime >= PROGRESS_INTERVAL_MS || p - lastReportProgress >= PROGRESS_MIN_DELTA) {
                            lastReportTime = now;
                            lastReportProgress = p;
                            cb.onProgress(p);
                        }
                    } else if (p > lastReportProgress) {
                        lastUnknownReportBytes = curBytes;
                        lastReportTime = now;
                        lastReportProgress = p;
                        cb.onProgress(p);
                    }
                }

                if (entryCount == 0) {
                    throw new Exception("所选压缩包为空或不是有效的 .zip 文件");
                }
            } finally {
                try { zis.close(); } catch (Exception ignored) { }
            }
        } finally {
            try { bis.close(); } catch (Exception ignored) { }
            try { raw.close(); } catch (Exception ignored) { }
        }
    }

    private static void copyUriToFile(ContentResolver resolver, Uri uri, String dstPath, FileKind kind) throws Exception {
        InputStream is = resolver.openInputStream(uri);
        if (is == null) throw new Exception("无法打开所选文件");

        File outFile = new File(dstPath);
        File parent = outFile.getParentFile();
        if (parent != null && !parent.exists()) {
            parent.mkdirs();
        }

        long total = 0L;
        byte[] buffer = new byte[COPY_BUFFER_SIZE];
        FileOutputStream fos = new FileOutputStream(outFile);
        try {
            int read;
            while ((read = is.read(buffer)) != -1) {
                if (read > 0) {
                    total += read;
                    if (kind == FileKind.LOG && total > 16L * 1024 * 1024) throw new Exception("日志文件不能超过 16 MiB");
                    if (kind == FileKind.JSON && total > 32L * 1024 * 1024) throw new Exception("手机导入文件不能超过 32 MiB");
                    fos.write(buffer, 0, read);
                }
            }
            fos.flush();
        } finally {
            try { fos.close(); } catch (Exception ignored) { }
            try { is.close(); } catch (Exception ignored) { }
        }

        if (total <= 0L) {
            deleteQuietly(dstPath);
            throw new Exception("所选文件为空");
        }
    }

    private static void deleteQuietly(String path) {
        if (path == null) return;
        try {
            File f = new File(path);
            if (f.exists()) f.delete();
        } catch (Exception ignored) { }
    }

    private static void deleteRecursively(File file) {
        if (file == null || !file.exists()) return;
        try {
            if (file.isDirectory()) {
                File[] children = file.listFiles();
                if (children != null) {
                    for (int i = 0; i < children.length; i++) {
                        deleteRecursively(children[i]);
                    }
                }
            }
            file.delete();
        } catch (Exception ignored) { }
    }
}
