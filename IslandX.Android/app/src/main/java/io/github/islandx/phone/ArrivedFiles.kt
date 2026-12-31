package io.github.islandx.phone

import android.content.ContentProvider
import android.content.ContentValues
import android.content.Context
import android.database.Cursor
import android.database.MatrixCursor
import android.net.Uri
import android.os.Environment
import android.os.ParcelFileDescriptor
import android.provider.OpenableColumns
import android.webkit.MimeTypeMap
import java.io.File
import java.io.FileNotFoundException

/**
 * Android 8 and 9: lets the app that opens a file from the PC read it. The files are in this app's own folder
 * there, and Android ends an app that hands out a plain file address. Only the app a file is opened with may
 * read, and only that file. (From Android 10 on they are in the phone's shared folders, which do this.)
 */
class ArrivedFiles : ContentProvider() {
    override fun onCreate() = true

    override fun openFile(uri: Uri, mode: String): ParcelFileDescriptor {
        if (mode != "r") throw SecurityException("Only to read.")
        return ParcelFileDescriptor.open(file(uri), ParcelFileDescriptor.MODE_READ_ONLY)
    }

    override fun query(uri: Uri, projection: Array<String>?, selection: String?, selectionArgs: Array<String>?, sortOrder: String?): Cursor {
        val f = file(uri)
        val columns = projection ?: arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE)
        return MatrixCursor(columns, 1).apply {
            addRow(columns.map {
                when (it) {
                    OpenableColumns.DISPLAY_NAME -> f.name
                    OpenableColumns.SIZE -> f.length()
                    else -> null
                }
            })
        }
    }

    override fun getType(uri: Uri): String =
        MimeTypeMap.getSingleton().getMimeTypeFromExtension(uri.lastPathSegment.orEmpty().substringAfterLast('.', "").lowercase())
            ?: "application/octet-stream"

    override fun insert(uri: Uri, values: ContentValues?): Uri? = null
    override fun update(uri: Uri, values: ContentValues?, selection: String?, selectionArgs: Array<String>?) = 0
    override fun delete(uri: Uri, selection: String?, selectionArgs: Array<String>?) = 0

    /** A file right in the folder, and nothing else: the name could try to lead out of it. */
    private fun file(uri: Uri): File {
        val folder = folder(context!!)
        val f = File(folder, uri.lastPathSegment.orEmpty())
        if (f.canonicalFile.parentFile != folder.canonicalFile || !f.isFile) throw FileNotFoundException("No such file.")
        return f
    }

    companion object {
        /** The app's own Downloads folder (Android/data/…), which needs no permission. */
        fun folder(context: Context) = File(context.getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS), "IslandX")

        fun address(context: Context, file: File): Uri =
            Uri.Builder().scheme("content").authority("${context.packageName}.files").appendPath(file.name).build()
    }
}
