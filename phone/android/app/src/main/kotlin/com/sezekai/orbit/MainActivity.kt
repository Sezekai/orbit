package com.sezekai.orbit

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.media.MediaScannerConnection
import android.media.ThumbnailUtils
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.os.Handler
import android.os.Looper
import android.os.StatFs
import android.provider.MediaStore
import android.provider.Settings
import android.util.Size
import android.webkit.MimeTypeMap
import androidx.core.content.ContextCompat
import androidx.core.content.FileProvider
import io.flutter.embedding.android.FlutterActivity
import io.flutter.embedding.engine.FlutterEngine
import io.flutter.plugin.common.MethodCall
import io.flutter.plugin.common.MethodChannel
import java.io.ByteArrayOutputStream
import java.io.File
import java.security.MessageDigest
import java.util.concurrent.Executors

/** The Android parts: storage access, thumbnails, fingerprints, opening files, updates, and staying connected. */
class MainActivity : FlutterActivity() {
    private val main = Handler(Looper.getMainLooper())
    private val pool = Executors.newFixedThreadPool(3)
    private val hashing = Executors.newSingleThreadExecutor()

    private fun later(result: MethodChannel.Result, on: java.util.concurrent.Executor = pool, work: () -> Any?) = on.execute {
        try { val v = work(); main.post { result.success(v) } } catch (e: Throwable) { main.post { result.error("orbit", e.message ?: e.javaClass.simpleName, null) } }
    }

    override fun configureFlutterEngine(flutterEngine: FlutterEngine) {
        super.configureFlutterEngine(flutterEngine)
        MethodChannel(flutterEngine.dartExecutor.binaryMessenger, "app_updater").setMethodCallHandler(::updater)
        MethodChannel(flutterEngine.dartExecutor.binaryMessenger, "orbit").setMethodCallHandler { call, result ->
            try {
                when (call.method) {
                    "root" -> result.success(Environment.getExternalStorageDirectory().absolutePath)
                    "name" -> result.success(deviceName())
                    "hasAccess" -> result.success(hasAccess())
                    "askAccess" -> { askAccess(); result.success(null) }
                    "askNotify" -> { if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 2); result.success(null) }
                    "space" -> later(result) { val s = StatFs(Environment.getExternalStorageDirectory().absolutePath); listOf(s.availableBytes, s.totalBytes) }
                    "thumb" -> later(result) { thumb(File(call.argument<String>("path")!!), call.argument<Int>("size")!!) }
                    "hash" -> later(result, hashing) { hash(File(call.argument<String>("path")!!)) }
                    "touch" -> later(result) { File(call.argument<String>("path")!!).setLastModified(call.argument<Number>("modified")!!.toLong()) }
                    "scan" -> { MediaScannerConnection.scanFile(applicationContext, call.argument<List<String>>("paths")!!.toTypedArray(), null, null); result.success(null) }
                    "open" -> result.success(open(File(call.argument<String>("path")!!)))
                    "link" -> {
                        val i = Intent(this, LinkService::class.java)
                        if (call.argument<Boolean>("on") == true) { i.putExtra("text", call.argument<String>("text")); ContextCompat.startForegroundService(this, i) } else stopService(i)
                        result.success(null)
                    }
                    else -> result.notImplemented()
                }
            } catch (e: Throwable) { result.error("orbit", e.message, null) }
        }
    }

    private fun hasAccess() = if (Build.VERSION.SDK_INT >= 30) Environment.isExternalStorageManager() else checkSelfPermission(Manifest.permission.WRITE_EXTERNAL_STORAGE) == PackageManager.PERMISSION_GRANTED
    private fun askAccess() {
        if (Build.VERSION.SDK_INT >= 30) {
            try { startActivity(Intent(Settings.ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION, Uri.parse("package:$packageName"))) } catch (_: Exception) { startActivity(Intent(Settings.ACTION_MANAGE_ALL_FILES_ACCESS_PERMISSION)) }
        } else requestPermissions(arrayOf(Manifest.permission.WRITE_EXTERNAL_STORAGE, Manifest.permission.READ_EXTERNAL_STORAGE), 1)
    }

    private fun mime(f: File) = MimeTypeMap.getSingleton().getMimeTypeFromExtension(f.extension.lowercase()) ?: "application/octet-stream"

    private fun thumb(f: File, size: Int): ByteArray? {
        val kind = mime(f)
        val b: Bitmap? = if (Build.VERSION.SDK_INT >= 29) {
            when {
                kind.startsWith("image/") -> ThumbnailUtils.createImageThumbnail(f, Size(size, size), null)
                kind.startsWith("video/") -> ThumbnailUtils.createVideoThumbnail(f, Size(size, size), null)
                else -> null
            }
        } else if (kind.startsWith("image/")) {
            val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }
            BitmapFactory.decodeFile(f.path, o)
            o.inSampleSize = maxOf(1, maxOf(o.outWidth, o.outHeight) / size); o.inJustDecodeBounds = false
            BitmapFactory.decodeFile(f.path, o)
        } else @Suppress("DEPRECATION") ThumbnailUtils.createVideoThumbnail(f.path, MediaStore.Images.Thumbnails.MINI_KIND)
        b ?: return null
        val out = ByteArrayOutputStream()
        b.compress(if (b.hasAlpha()) Bitmap.CompressFormat.PNG else Bitmap.CompressFormat.JPEG, 84, out)
        b.recycle()
        return out.toByteArray()
    }

    private fun hash(f: File): String {
        val d = MessageDigest.getInstance("SHA-256")
        f.inputStream().use { s -> val buf = ByteArray(1 shl 20); while (true) { val n = s.read(buf); if (n < 0) break; d.update(buf, 0, n) } }
        return d.digest().joinToString("") { "%02x".format(it) }
    }

    private fun open(f: File): Boolean = try {
        val uri = FileProvider.getUriForFile(this, "$packageName.files", f)
        startActivity(Intent.createChooser(Intent(Intent.ACTION_VIEW).setDataAndType(uri, mime(f)).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION), "Open with"))
        true
    } catch (_: Exception) { false }

    private fun deviceName(): String {
        val n = try { Settings.Global.getString(contentResolver, Settings.Global.DEVICE_NAME) } catch (_: Exception) { null }
        return if (!n.isNullOrBlank()) n else "${Build.MANUFACTURER.replaceFirstChar { it.uppercase() }} ${Build.MODEL}"
    }

    private fun updater(call: MethodCall, result: MethodChannel.Result) {
        try {
            when (call.method) {
                "canInstall" -> result.success(packageManager.canRequestPackageInstalls())
                "openInstallSettings" -> { startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:$packageName")).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)); result.success(true) }
                "install" -> {
                    val uri = FileProvider.getUriForFile(this, "$packageName.files", File(call.argument<String>("path")!!))
                    startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(uri, "application/vnd.android.package-archive").addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK))
                    result.success(true)
                }
                else -> result.notImplemented()
            }
        } catch (e: Exception) { result.error("update", e.message, null) }
    }
}
