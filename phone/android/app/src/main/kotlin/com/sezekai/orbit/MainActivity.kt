package com.sezekai.orbit

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Color
import android.graphics.ImageDecoder
import android.graphics.pdf.PdfRenderer
import android.media.MediaScannerConnection
import android.media.ThumbnailUtils
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.os.Handler
import android.os.Looper
import android.os.ParcelFileDescriptor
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
import java.nio.ByteBuffer
import java.security.MessageDigest
import java.util.concurrent.Executors
import java.util.zip.ZipFile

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

    /** Android's own thumbnails use the tiny picture cameras store inside a photo, whatever size is asked for, so photos are read here. */
    private fun picture(from: ImageDecoder.Source, size: Int): Bitmap = ImageDecoder.decodeBitmap(from) { d, info, _ ->
        val k = size.toFloat() / maxOf(info.size.width, info.size.height)
        if (k < 1) d.setTargetSize(maxOf(1, Math.round(info.size.width * k)), maxOf(1, Math.round(info.size.height * k)))
        d.allocator = ImageDecoder.ALLOCATOR_SOFTWARE
    }

    private val pages = setOf("jpg", "jpeg", "png", "webp", "gif", "bmp")
    private fun ext(n: String) = n.substringAfterLast('.', "").lowercase()
    /** Page 2 before page 10. */
    private fun natural(n: String) = Regex("\\d+").replace(n.lowercase()) { it.value.padStart(12, '0') }
    private fun inside(f: File, size: Int): Bitmap? = ZipFile(f).use { z ->
        val all = z.entries().asSequence().filter { !it.isDirectory && ext(it.name) in pages && !it.name.contains("__MACOSX") && !it.name.substringAfterLast('/').startsWith('.') && it.size < 80L shl 20 }.toList()
        val first = if (ext(f.name) != "epub") all.minByOrNull { natural(it.name) } else {
            // the book's own list of files says which picture is the cover
            val opf = z.entries().asSequence().firstOrNull { ext(it.name) == "opf" && it.size < 4L shl 20 }
            val text = opf?.let { z.getInputStream(it).bufferedReader().readText() } ?: ""
            val items = Regex("<(?:\\w+:)?item\\b[^>]*>").findAll(text).map { it.value }.toList()
            fun attr(s: String, k: String) = Regex("\\b$k\\s*=\\s*[\"']([^\"']*)").find(s)?.groupValues?.get(1)
            val id = Regex("<(?:\\w+:)?meta\\b[^>]*>").findAll(text).map { it.value }.firstOrNull { attr(it, "name") == "cover" }?.let { attr(it, "content") }
            val href = (items.firstOrNull { attr(it, "properties")?.contains("cover-image") == true } ?: items.firstOrNull { id != null && attr(it, "id") == id })?.let { attr(it, "href") }?.let { Uri.decode(it) }?.substringAfterLast("../")
            all.firstOrNull { href != null && (it.name == href || it.name.endsWith("/$href")) } ?: all.firstOrNull { it.name.contains("cover", true) } ?: all.maxByOrNull { it.size }
        }
        first?.let { picture(ImageDecoder.createSource(ByteBuffer.wrap(z.getInputStream(it).readBytes())), size) }
    }
    private fun page(f: File, size: Int): Bitmap = ParcelFileDescriptor.open(f, ParcelFileDescriptor.MODE_READ_ONLY).use { fd -> PdfRenderer(fd).use { r -> r.openPage(0).use { p ->
        val k = size.toFloat() / maxOf(p.width, p.height)
        Bitmap.createBitmap(maxOf(1, Math.round(p.width * k)), maxOf(1, Math.round(p.height * k)), Bitmap.Config.ARGB_8888).also { it.eraseColor(Color.WHITE); p.render(it, null, null, PdfRenderer.Page.RENDER_MODE_FOR_DISPLAY); it.setHasAlpha(false) }
    } } }

    private fun thumb(f: File, size: Int): ByteArray? {
        val kind = mime(f)
        val b: Bitmap? = if (Build.VERSION.SDK_INT >= 29) {
            when {
                ext(f.name) == "pdf" -> page(f, size)
                ext(f.name) in setOf("cbz", "cbr", "epub") -> inside(f, size)
                kind.startsWith("image/") -> try { picture(ImageDecoder.createSource(f), size) } catch (e: Exception) { ThumbnailUtils.createImageThumbnail(f, Size(size, size), null) }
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
        b.compress(if (b.hasAlpha()) Bitmap.CompressFormat.PNG else Bitmap.CompressFormat.JPEG, 90, out)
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
