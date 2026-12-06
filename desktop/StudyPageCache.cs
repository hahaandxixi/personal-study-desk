using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

internal sealed class StudyPageCache : IDisposable
{
    private const int Row = 100;
    private const int Done = 101;
    private static readonly IntPtr Transient = new IntPtr(-1);
    private IntPtr database;
    private IntPtr statement;
    public StudyPageCache(string path, string root, StudyQuery.Term[] terms)
    {
        string rootKey = (root.Length == 3 ? root : root.TrimEnd('\\')).ToLowerInvariant();
        try
        {
            Require(sqlite3_open_v2(Utf8(path), out database, 1, IntPtr.Zero));
            Require(sqlite3_busy_timeout(database, 250));
            Prepare("PRAGMA user_version");
            if (sqlite3_step(statement) != Row || sqlite3_column_int(statement, 0) != 1)
                throw new IOException("无法识别学习资料页缓存。");
            sqlite3_finalize(statement);
            statement = IntPtr.Zero;

            string[] hits = terms.Select((term, index) =>
            {
                string parameter = "?" + (index + 5).ToString(CultureInfo.InvariantCulture);
                return term.Han ? "instr(p.search_text, " + parameter + ") > 0" :
                    "(' ' || p.search_text || ' ') GLOB " + parameter;
            }).ToArray();
            string weight = String.Join(" + ", hits.Select((hit, index) =>
                "(CASE WHEN " + hit + " THEN " + (terms[index].Partial ? 1 : terms[index].Weight) + " ELSE 0 END)"));
            // A current document still produces a row when no stored page matches.
            Prepare("SELECT p.page_number, p.page_text FROM documents d LEFT JOIN pages p " +
                "ON p.source_root = d.source_root AND p.relative_path = d.relative_path " +
                "AND (" + String.Join(" OR ", hits) + ") " +
                "WHERE d.source_root = ?1 AND d.relative_path = ?2 " +
                "AND d.source_length = ?3 AND d.mtime_ms = ?4 " +
                "ORDER BY " + weight + " DESC, p.page_number ASC LIMIT 3");
            Bind(1, rootKey);
            for (int i = 0; i < terms.Length; i++)
                Bind(i + 5, terms[i].Han ? terms[i].Text : "*[^a-z0-9_+#]" + terms[i].Text + "[^a-z0-9_+#]*");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public List<Page> Read(string relativePath, long length, long mtimeMs, out bool isCurrent)
    {
        isCurrent = false;
        var pages = new List<Page>(3);
        try
        {
            Bind(2, relativePath);
            Require(sqlite3_bind_int64(statement, 3, length));
            Require(sqlite3_bind_int64(statement, 4, mtimeMs));
            int code;
            while ((code = sqlite3_step(statement)) == Row)
            {
                isCurrent = true;
                int number = sqlite3_column_int(statement, 0);
                IntPtr value = sqlite3_column_text(statement, 1);
                int lengthBytes = sqlite3_column_bytes(statement, 1);
                if (number <= 0 || value == IntPtr.Zero || lengthBytes <= 0 || lengthBytes > 14400) continue;
                var bytes = new byte[lengthBytes];
                Marshal.Copy(value, bytes, 0, lengthBytes);
                pages.Add(new Page { Number = number, Text = Encoding.UTF8.GetString(bytes) });
            }
            if (code != Done) Require(code);
            return pages;
        }
        finally { sqlite3_reset(statement); }
    }

    public void Dispose()
    {
        if (statement != IntPtr.Zero) sqlite3_finalize(statement);
        if (database != IntPtr.Zero) sqlite3_close(database);
        statement = database = IntPtr.Zero;
    }

    private void Prepare(string query)
    {
        Require(sqlite3_prepare_v2(database, Utf8(query), -1, out statement, IntPtr.Zero));
    }

    private void Bind(int index, string input)
    {
        byte[] value = Utf8(input);
        Require(sqlite3_bind_text(statement, index, value, value.Length - 1, Transient));
    }

    private static byte[] Utf8(string value) { return Encoding.UTF8.GetBytes(value + '\0'); }
    private static void Require(int code) { if (code != 0) throw new IOException("暂时无法读取学习资料页缓存（" + code + "）。"); }

    public sealed class Page
    {
        public int Number;
        public string Text;
    }

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_open_v2(byte[] file, out IntPtr database, int flags, IntPtr vfs);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_busy_timeout(IntPtr database, int milliseconds);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_prepare_v2(IntPtr database, byte[] query, int length, out IntPtr statement, IntPtr tail);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_bind_text(IntPtr statement, int index, byte[] value, int bytes, IntPtr destructor);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_bind_int64(IntPtr statement, int index, long value);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_step(IntPtr statement);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_column_int(IntPtr statement, int column);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_column_bytes(IntPtr statement, int column);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_reset(IntPtr statement);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_finalize(IntPtr statement);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_close(IntPtr database);
}
