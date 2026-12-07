using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Axiom.DesktopHost;

internal static class FileCommands
{
    public static object Save(JsonElement payload)
    {
        var path = payload.GetProperty("path").GetString();
        var text = payload.GetProperty("text").GetString();
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || text is null)
            throw new ArgumentException("Неверные параметры сохранения файла.");
        var hasExpected = payload.TryGetProperty("expectedHash", out var expectedValue);
        var expected = hasExpected && expectedValue.ValueKind != JsonValueKind.Null ? expectedValue.GetString() : null;
        var exact = payload.TryGetProperty("exact", out var exactValue) && exactValue.GetBoolean();
        var bytes = Encoding.UTF8.GetBytes(text);
        // Новый текст полностью записывается и синхронизируется на том же томе
        // до изменения исходного файла. Никогда не обрезаем исходник на месте.
        var name = Path.GetFileName(path);
        var prefix = Path.Combine(Path.GetDirectoryName(path)!, ".axiom-save-" + name[..Math.Min(name.Length, 48)] + "-" + Guid.NewGuid().ToString("N"));
        var temporary = prefix + ".tmp";
        var backup = prefix + ".bak";
        var preserve = false;
        try
        {
            using (var staged = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                const int blockSize = 64 * 1024;
                for (var offset = 0; offset < bytes.Length; offset += Math.Min(blockSize, bytes.Length - offset))
                    staged.Write(bytes.AsSpan(offset, Math.Min(blockSize, bytes.Length - offset)));
                staged.Flush(true);
            }
            var forceConflict = false;
            for (;;)
            {
                FileStream stream;
                try
                {
                    // Delete нужен Windows ReplaceFile; обычные чужие записи
                    // запрещены до завершения замены. Читатели не могут писать.
                    stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete);
                }
                catch (FileNotFoundException)
                {
                    if (forceConflict || (hasExpected && expected is not null))
                        return Conflict(true, null);
                    try { File.Move(temporary, path, false); return Saved(); }
                    catch (IOException) when (File.Exists(path)) { forceConflict = true; continue; }
                }

                string rawHash;
                using (stream)
                {
                    // Замена имени файла не эквивалентна записи через ссылку.
                    // Не меняем молча семантику специальных/связанных файлов.
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
                        !GetFileInformationByHandle(stream.SafeFileHandle, out var information) ||
                        information.NumberOfLinks != 1)
                        throw new IOException("Защищённое сохранение требует обычного файла без дополнительных ссылок.");
                    using var original = new MemoryStream();
                    stream.CopyTo(original);
                    var oldBytes = original.ToArray();
                    rawHash = Hash(oldBytes);
                    var comparedHash = exact ? rawHash : Hash(Encoding.UTF8.GetBytes(Normalize(Encoding.UTF8.GetString(oldBytes))));
                    if (forceConflict || (hasExpected && comparedHash != expected)) return Conflict(false, rawHash);

                    // Проверяем привязку имени непосредственно перед заменой:
                    // дескриптор мог остаться на уже переименованном файле.
                    SafeFileHandle currentPath;
                    try { currentPath = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
                    catch (FileNotFoundException) { forceConflict = true; continue; }
                    using (currentPath)
                    {
                        if (!GetFileInformationByHandle(currentPath, out var currentInformation))
                            throw new IOException("Не удалось проверить идентичность файла перед заменой.");
                        if (information.VolumeSerial != currentInformation.VolumeSerial ||
                            information.IndexHigh != currentInformation.IndexHigh || information.IndexLow != currentInformation.IndexLow)
                        {
                            forceConflict = true;
                            continue;
                        }
                        if (currentInformation.NumberOfLinks != 1 || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                            throw new IOException("Защищённое сохранение требует обычного файла без дополнительных ссылок.");

                        // При ошибке ReplaceFile возможны разные состояния имён.
                        // Не уничтожаем ни резервную, ни подготовленную версию.
                        preserve = true;
                        try { File.Replace(temporary, path, backup); }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                        {
                            throw new IOException("Не удалось заменить файл. Проверьте исходник и возможные копии: " + temporary + "; " + backup, e);
                        }
                    }
                }
                // Разрешение удаления допускает внешнее переименование. Проверяем
                // фактически вытесненные байты; при отличии сохраняем их отдельно
                // и не сообщаем успешное условное сохранение.
                if (Hash(File.ReadAllBytes(backup)) != rawHash)
                    throw new IOException("Файл был заменён извне во время сохранения. Вытесненная версия сохранена: " + backup);
                preserve = false;
                return Saved();
            }
        }
        finally
        {
            if (!preserve)
            {
                TryDelete(temporary);
                TryDelete(backup);
            }
        }
    }

    private static object Saved() => new { saved = true, conflict = false, missing = false, currentHash = (string?)null };
    private static object Conflict(bool missing, string? hash) => new { saved = false, conflict = true, missing, currentHash = hash };

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes, CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
        public uint VolumeSerial, SizeHigh, SizeLow, NumberOfLinks, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);

    private static string Normalize(string text) => (text.StartsWith('\uFEFF') ? text[1..] : text).Replace("\r\n", "\n").Replace('\r', '\n');
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
