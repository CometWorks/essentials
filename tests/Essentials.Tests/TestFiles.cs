using System.IO;
using System.Text;

namespace Essentials.Tests;

internal static class TestFiles
{
    /// <summary>
    /// Writes <paramref name="text"/> to a temporary name next to <paramref name="path"/> and moves
    /// it into place, the way the plugin writes its own files, so a test never leaves a truncated file.
    /// </summary>
    public static void WriteAllTextAtomically(string path, string text)
    {
        string temporary = path + ".tmp";
        byte[] bytes = new UTF8Encoding(false).GetBytes(text);
        using (FileStream stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(true);
        }

        if (File.Exists(path))
            File.Replace(temporary, path, null);
        else
            File.Move(temporary, path);
    }
}
