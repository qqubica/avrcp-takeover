namespace AvrcpTakeover;

public static class Log
{
    static readonly object Gate = new();
    static string? _path;
    public static bool ToConsole;

    public static void Init(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _path = path;
    }

    public static void Write(string message)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {message}";
        lock (Gate)
        {
            if (ToConsole) Console.WriteLine(line);
            if (_path == null) return;
            try
            {
                var info = new FileInfo(_path);
                if (info.Exists && info.Length > 4_000_000) File.Move(_path, _path + ".old", true);
                File.AppendAllText(_path, line + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static string Hex(ReadOnlySpan<byte> data) => Convert.ToHexString(data);
}
