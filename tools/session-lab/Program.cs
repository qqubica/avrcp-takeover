using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.Media;
using Windows.Media.Control;
using Windows.Media.Playback;

// Test tool for avrcp-takeover: fake media sessions, a watcher of the "current" session, and a tone that nobody hears.
// It stops at once when any Bluetooth playback device is connected: a fake session that pauses while it is
// "current" would make a Bluetooth amplifier go silent.
//
// SessionLab session <id> <title> <script>
//     Makes a media session with that id (use ids that start with "exp."). The script is a comma list:
//     P = playing, S = paused, a number = wait that many seconds, N = new session that plays, U = change the title,
//     JS:<id> / JP:<id> / JT:<id> = send Pause / Play / Stop to the session <id>, W:<id>:<Pause|Play> = Pause or Play,
//     but only at a moment when no real program plays. A title that ends in "REACT" makes the session obey Play and Pause buttons.
//     R, R0, RC, RS, PP, I:<id> are the ways that did NOT take "current" from a playing session (kept as a record).
// SessionLab watch <seconds>
//     Prints all sessions and the current one at each change (4 ms steps).
// SessionLab tone <part of a playback device name> <seconds>
//     Plays 440 Hz at -60 dBFS to that device, so its sound meter shows sound.
static class P
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    // PKEY_Device_EnumeratorName: BTHENUM, BTHHFENUM, ... for Bluetooth audio devices.
    const string EnumeratorName = "{a45c254e-df1c-4efd-8020-67d146a850e0},24";

    static bool BluetoothActive()
    {
        using var render = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render");
        if (render == null) return false;
        foreach (string name in render.GetSubKeyNames())
        {
            using var key = render.OpenSubKey(name);
            if (key?.GetValue("DeviceState") is not int state || state != 1) continue;
            using var props = key.OpenSubKey("Properties");
            if (props == null) continue;
            if (props.GetValue(EnumeratorName) is string e && e.StartsWith("BTH", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    static string T() => DateTime.Now.ToString("HH:mm:ss.fff");

    static int Main(string[] a)
    {
        if (BluetoothActive()) { Console.WriteLine("ABORT: a Bluetooth playback device is connected"); return 9; }
        if (a[0] == "tone")
        {
            // tone <part of device name> <seconds>: a 440 Hz tone at -60 dBFS (not audible) to one playback device.
            string wav = Path.Combine(Path.GetTempPath(), "exp-tone.wav");
            int rate = 48000, n = rate * 2;
            using (var w = new BinaryWriter(File.Create(wav)))
            {
                w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
                w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(n * 2);
                for (int i = 0; i < n; i++) w.Write((short)(33 * Math.Sin(2 * Math.PI * 440 * i / rate)));
            }
            var devices = Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(Windows.Media.Devices.MediaDevice.GetAudioRenderSelector()).AsTask().Result;
            var device = devices.FirstOrDefault(d => d.Name.Contains(a[1], StringComparison.OrdinalIgnoreCase));
            if (device == null) { Console.WriteLine("tone: device not found; have: " + string.Join(" | ", devices.Select(d => d.Name))); return 8; }
            var tp = new MediaPlayer();
            tp.CommandManager.IsEnabled = false;
            tp.AudioDevice = device;
            tp.IsLoopingEnabled = true;
            tp.Source = Windows.Media.Core.MediaSource.CreateFromUri(new Uri(wav));
            tp.Play();
            Console.WriteLine(T() + " tone on " + device.Name);
            Thread.Sleep((int)(double.Parse(a[2]) * 1000));
            tp.Dispose();
            Console.WriteLine(T() + " tone end");
            return 0;
        }
        if (a[0] == "watch")
        {
            var m = GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().Result;
            string last = "";
            var end = DateTime.UtcNow.AddSeconds(double.Parse(a[1]));
            while (DateTime.UtcNow < end)
            {
                if (BluetoothActive()) { Console.WriteLine("ABORT: a Bluetooth playback device is connected"); return 9; }
                string cur = "";
                try { cur = m.GetCurrentSession()?.SourceAppUserModelId ?? "(none)"; } catch { cur = "(err)"; }
                var parts = new List<string>();
                try { foreach (var s in m.GetSessions()) parts.Add(s.SourceAppUserModelId + "=" + s.GetPlaybackInfo()?.PlaybackStatus); } catch { }
                string now = "current=" + cur + " | " + string.Join(", ", parts);
                if (now != last) { Console.WriteLine(T() + " " + now); last = now; }
                Thread.Sleep(4);
            }
            return 0;
        }
        SetCurrentProcessExplicitAppUserModelID(a[1]);
        MediaPlayer player = null!; SystemMediaTransportControls smtc = null!;
        void Create()
        {
            player = new MediaPlayer();
            player.CommandManager.IsEnabled = false;
            smtc = player.SystemMediaTransportControls;
            smtc.IsEnabled = true; smtc.IsPlayEnabled = true; smtc.IsPauseEnabled = true;
            var mine = smtc; smtc.ButtonPressed += (_, e) => { Console.WriteLine(T() + " " + a[1] + " button " + e.Button); if (a[2].EndsWith("REACT")) { if (e.Button == SystemMediaTransportControlsButton.Pause) mine.PlaybackStatus = MediaPlaybackStatus.Paused; if (e.Button == SystemMediaTransportControlsButton.Play) mine.PlaybackStatus = MediaPlaybackStatus.Playing; } };
            smtc.DisplayUpdater.Type = MediaPlaybackType.Music;
            smtc.DisplayUpdater.MusicProperties.Title = a[2];
            smtc.DisplayUpdater.Update();
        }
        Create();
        foreach (string step in a[3].Split(','))
        {
            if (BluetoothActive()) { Console.WriteLine("ABORT: a Bluetooth playback device is connected"); break; }
            if (step == "P") { smtc.PlaybackStatus = MediaPlaybackStatus.Playing; Console.WriteLine(T() + " " + a[1] + " -> Playing"); }
            else if (step == "S") { smtc.PlaybackStatus = MediaPlaybackStatus.Paused; Console.WriteLine(T() + " " + a[1] + " -> Paused"); }
            else if (step == "R") { smtc.PlaybackStatus = MediaPlaybackStatus.Paused; Thread.Sleep(50); smtc.PlaybackStatus = MediaPlaybackStatus.Playing; Console.WriteLine(T() + " " + a[1] + " reassert"); }
            else if (step == "R0") { smtc.PlaybackStatus = MediaPlaybackStatus.Paused; smtc.PlaybackStatus = MediaPlaybackStatus.Playing; Console.WriteLine(T() + " " + a[1] + " reassert, no gap"); }
            else if (step == "RC") { smtc.PlaybackStatus = MediaPlaybackStatus.Changing; Thread.Sleep(50); smtc.PlaybackStatus = MediaPlaybackStatus.Playing; Console.WriteLine(T() + " " + a[1] + " reassert by Changing"); }
            else if (step == "RS") { smtc.PlaybackStatus = MediaPlaybackStatus.Stopped; Thread.Sleep(50); smtc.PlaybackStatus = MediaPlaybackStatus.Playing; Console.WriteLine(T() + " " + a[1] + " reassert by Stopped"); }
            else if (step == "PP") { smtc.PlaybackStatus = MediaPlaybackStatus.Playing; Console.WriteLine(T() + " " + a[1] + " Playing set again"); }
            else if (step == "N") { var old = player; var oldS = smtc; Create(); smtc.PlaybackStatus = MediaPlaybackStatus.Playing; oldS.IsEnabled = false; old.Dispose(); Console.WriteLine(T() + " " + a[1] + " new session, Playing"); }
            else if (step.StartsWith("W:"))
            {
                // W:<aumid>:<Pause|Play> = wait (20 s at most) until no real program plays, then send the command to that session.
                var p = step.Split(':');
                var m = GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().Result;
                bool sent = false;
                for (int n = 0; n < 200 && !sent; n++)
                {
                    var all = m.GetSessions();
                    bool realPlays = all.Any(s => !s.SourceAppUserModelId.StartsWith("exp.") && s.SourceAppUserModelId != p[1]
                        && s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
                    var target = all.FirstOrDefault(s => s.SourceAppUserModelId == p[1]);
                    if (!realPlays && target != null)
                    {
                        bool ok = p[2] == "Pause" ? target.TryPauseAsync().AsTask().Result : target.TryPlayAsync().AsTask().Result;
                        Console.WriteLine(T() + " " + a[1] + " sent " + p[2] + " to " + p[1] + " -> " + ok);
                        sent = true;
                    }
                    else Thread.Sleep(100);
                }
                if (!sent) Console.WriteLine(T() + " " + a[1] + " did not send " + p[2] + ": a real program played all the time");
            }
            else if (step.StartsWith("I:") || step.StartsWith("JP:") || step.StartsWith("JS:") || step.StartsWith("JT:"))
            {
                // I:<aumid> = send Play to that session; JS:<aumid> = send Pause; JP = Play; JT = Stop. All through the public GSMTC API.
                string target = step[(step.IndexOf(':') + 1)..];
                var m = GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().Result;
                foreach (var s in m.GetSessions())
                    if (s.SourceAppUserModelId == target)
                    {
                        bool ok = step.StartsWith("JS:") ? s.TryPauseAsync().AsTask().Result
                            : step.StartsWith("JT:") ? s.TryStopAsync().AsTask().Result
                            : s.TryPlayAsync().AsTask().Result;
                        Console.WriteLine(T() + " " + a[1] + " sent " + step + " -> " + ok);
                    }
            }
            else if (step == "U") { smtc.DisplayUpdater.MusicProperties.Title = a[2] + " " + T(); smtc.DisplayUpdater.Update(); Console.WriteLine(T() + " " + a[1] + " metadata update"); }
            else Thread.Sleep((int)(double.Parse(step) * 1000));
        }
        smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
        smtc.IsEnabled = false;
        player.Dispose();
        return 0;
    }
}
