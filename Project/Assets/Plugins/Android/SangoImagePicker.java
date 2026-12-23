package com.sango.picker;

import android.app.Activity;
import android.app.Fragment;
import android.app.FragmentManager;
import android.app.FragmentTransaction;
import android.content.ContentResolver;
import android.content.Intent;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Matrix;
import android.media.ExifInterface;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.provider.MediaStore;

import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;

public final class SangoImagePicker {
    private static final int MAX_DIMENSION = 2048;
    private static final String FRAGMENT_TAG = "SangoImagePickerFragment";

    public interface Callback {
        void onImagePicked(String path);
        void onCancelled();
        void onError(String message);
    }

    private SangoImagePicker() { }

    public static void pickImage(final Activity activity, final String outputPath, final Callback callback) {
        if (activity == null || outputPath == null || callback == null) {
            if (callback != null) callback.onError("参数无效");
            return;
        }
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
                    fragment.outputPath = outputPath;
                    fragment.callback = callback;
                    FragmentTransaction ft = fm.beginTransaction();
                    ft.add(fragment, FRAGMENT_TAG);
                    ft.commitAllowingStateLoss();
                } catch (Exception e) {
                    callback.onError(e.getMessage() != null ? e.getMessage() : "启动相册失败");
                }
            }
        });
    }

    public static final class PickerFragment extends Fragment {
        private static final int REQUEST_PICK_IMAGE = 0x5A11;

        String outputPath;
        Callback callback;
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
                Intent intent = null;
                if (Build.VERSION.SDK_INT >= 33) {
                    Intent pickIntent = new Intent(MediaStore.ACTION_PICK_IMAGES);
                    pickIntent.setType("image/*");
                    if (pickIntent.resolveActivity(activity.getPackageManager()) != null) {
                        intent = pickIntent;
                    }
                }
                if (intent == null) {
                    Intent getContent = new Intent(Intent.ACTION_GET_CONTENT);
                    getContent.addCategory(Intent.CATEGORY_OPENABLE);
                    getContent.setType("image/*");
                    intent = Intent.createChooser(getContent, "选择图片");
                }
                startActivityForResult(intent, REQUEST_PICK_IMAGE);
            } catch (Exception e) {
                notifyError(e.getMessage() != null ? e.getMessage() : "无法打开系统相册");
            }
        }

        @Override
        public void onActivityResult(int requestCode, int resultCode, Intent data) {
            super.onActivityResult(requestCode, resultCode, data);
            if (requestCode != REQUEST_PICK_IMAGE || handled) return;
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
            final String dstPath = outputPath;
            final Callback cb = callback;
            removeSelf();

            new Thread(new Runnable() {
                @Override
                public void run() {
                    try {
                        decodeAndSavePng(resolver, uri, dstPath);
                        if (cb != null) cb.onImagePicked(dstPath);
                    } catch (Exception e) {
                        if (cb != null) {
                            cb.onError(e.getMessage() != null ? e.getMessage() : "图片解码失败");
                        }
                    }
                }
            }, "SangoImageDecode").start();
        }

        private void notifyCancelled() {
            Callback cb = callback;
            callback = null;
            removeSelf();
            if (cb != null) cb.onCancelled();
        }

        private void notifyError(String message) {
            Callback cb = callback;
            callback = null;
            removeSelf();
            if (cb != null) cb.onError(message);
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

    private static void decodeAndSavePng(ContentResolver resolver, Uri uri, String dstPath) throws Exception {
        BitmapFactory.Options bounds = new BitmapFactory.Options();
        bounds.inJustDecodeBounds = true;
        InputStream boundStream = resolver.openInputStream(uri);
        if (boundStream == null) throw new Exception("无法打开所选图片");
        try {
            BitmapFactory.decodeStream(boundStream, null, bounds);
        } finally {
            boundStream.close();
        }

        if (bounds.outWidth <= 0 || bounds.outHeight <= 0) {
            throw new Exception("不支持的图片格式或文件已损坏");
        }

        int sampleSize = 1;
        int maxEdge = Math.max(bounds.outWidth, bounds.outHeight);
        while (maxEdge / sampleSize > MAX_DIMENSION) {
            sampleSize *= 2;
        }

        int orientation = ExifInterface.ORIENTATION_NORMAL;
        if (Build.VERSION.SDK_INT >= 24) {
            InputStream exifStream = resolver.openInputStream(uri);
            if (exifStream != null) {
                try {
                    ExifInterface exif = new ExifInterface(exifStream);
                    orientation = exif.getAttributeInt(ExifInterface.TAG_ORIENTATION, ExifInterface.ORIENTATION_NORMAL);
                } catch (Exception ignored) {
                } finally {
                    exifStream.close();
                }
            }
        }

        BitmapFactory.Options decodeOpts = new BitmapFactory.Options();
        decodeOpts.inSampleSize = sampleSize;
        decodeOpts.inPreferredConfig = Bitmap.Config.ARGB_8888;
        Bitmap bitmap;
        InputStream decodeStream = resolver.openInputStream(uri);
        if (decodeStream == null) throw new Exception("无法读取所选图片");
        try {
            bitmap = BitmapFactory.decodeStream(decodeStream, null, decodeOpts);
        } finally {
            decodeStream.close();
        }
        if (bitmap == null) throw new Exception("图片解码返回空对象");

        Bitmap oriented = applyOrientationAndLimit(bitmap, orientation);
        if (oriented != bitmap) {
            bitmap.recycle();
        }

        File outFile = new File(dstPath);
        File parent = outFile.getParentFile();
        if (parent != null && !parent.exists()) {
            parent.mkdirs();
        }
        FileOutputStream fos = new FileOutputStream(outFile);
        try {
            if (!oriented.compress(Bitmap.CompressFormat.PNG, 100, fos)) {
                throw new Exception("写入临时 PNG 失败");
            }
            fos.flush();
        } finally {
            fos.close();
            oriented.recycle();
        }
    }

    private static Bitmap applyOrientationAndLimit(Bitmap src, int orientation) {
        Matrix matrix = new Matrix();
        switch (orientation) {
            case ExifInterface.ORIENTATION_FLIP_HORIZONTAL:
                matrix.setScale(-1f, 1f);
                break;
            case ExifInterface.ORIENTATION_ROTATE_180:
                matrix.setRotate(180f);
                break;
            case ExifInterface.ORIENTATION_FLIP_VERTICAL:
                matrix.setScale(1f, -1f);
                break;
            case ExifInterface.ORIENTATION_TRANSPOSE:
                matrix.setRotate(90f);
                matrix.postScale(-1f, 1f);
                break;
            case ExifInterface.ORIENTATION_ROTATE_90:
                matrix.setRotate(90f);
                break;
            case ExifInterface.ORIENTATION_TRANSVERSE:
                matrix.setRotate(-90f);
                matrix.postScale(-1f, 1f);
                break;
            case ExifInterface.ORIENTATION_ROTATE_270:
                matrix.setRotate(-90f);
                break;
            default:
                break;
        }

        int w = src.getWidth();
        int h = src.getHeight();
        int maxEdge = Math.max(w, h);
        if (maxEdge > MAX_DIMENSION) {
            float scale = (float) MAX_DIMENSION / (float) maxEdge;
            matrix.postScale(scale, scale);
        }

        if (matrix.isIdentity()) {
            return src;
        }
        Bitmap transformed = Bitmap.createBitmap(src, 0, 0, w, h, matrix, true);
        return transformed != null ? transformed : src;
    }
}
