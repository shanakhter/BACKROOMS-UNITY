package com.backrooms.unlisted;

import android.content.ContentProvider;
import android.content.ContentValues;
import android.database.Cursor;
import android.net.Uri;
import android.os.ParcelFileDescriptor;
import java.io.File;
import java.io.FileNotFoundException;
import java.io.IOException;

/**
 * Minimal zero-AndroidX read-only ContentProvider strictly serving
 * updates/BackroomsUnlisted_Update.apk to Android's native Package Installer.
 */
public final class UnlistedApkProvider extends ContentProvider {
    private static final String ALLOWED_PATH = "/update.apk";
    private static final String RELATIVE_APK = "updates/BackroomsUnlisted_Update.apk";

    @Override
    public boolean onCreate() {
        return true;
    }

    @Override
    public ParcelFileDescriptor openFile(Uri uri, String mode) throws FileNotFoundException {
        if (uri == null || !ALLOWED_PATH.equals(uri.getPath())) {
            throw new FileNotFoundException("Disallowed URI path");
        }
        if (mode == null || !"r".equals(mode)) {
            throw new SecurityException("Read-only provider");
        }
        if (getContext() == null) {
            throw new FileNotFoundException("Missing context");
        }

        File target = resolveUpdateApk(getContext().getExternalFilesDir(null));
        if (target == null || !target.exists()) {
            target = resolveUpdateApk(getContext().getFilesDir());
        }
        if (target == null || !target.exists()) {
            throw new FileNotFoundException("Update APK not found");
        }
        return ParcelFileDescriptor.open(target, ParcelFileDescriptor.MODE_READ_ONLY);
    }

    private File resolveUpdateApk(File root) {
        if (root == null) return null;
        try {
            File updatesDir = new File(root, "updates").getCanonicalFile();
            File apk = new File(root, RELATIVE_APK).getCanonicalFile();
            String prefix = updatesDir.getPath() + File.separator;
            if (!apk.getPath().startsWith(prefix)) {
                return null;
            }
            return apk;
        } catch (IOException ex) {
            return null;
        }
    }

    @Override
    public String getType(Uri uri) {
        return "application/vnd.android.package-archive";
    }

    @Override
    public Cursor query(Uri uri, String[] projection, String selection, String[] selectionArgs, String sortOrder) {
        return null;
    }

    @Override
    public Uri insert(Uri uri, ContentValues values) {
        return null;
    }

    @Override
    public int delete(Uri uri, String selection, String[] selectionArgs) {
        return 0;
    }

    @Override
    public int update(Uri uri, ContentValues values, String selection, String[] selectionArgs) {
        return 0;
    }
}
