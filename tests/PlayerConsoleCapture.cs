// SYNTHETIC TEST ONLY. Captures a private Windows console, never a game process.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

/// <summary>Captures only the console created for the isolated player BAT test and saves the observed cells and attributes.</summary>
internal static class PlayerConsoleCapture
{
    /// <summary>Console coordinates or dimensions, measured in character cells.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Coord
    {
        /// <summary>Horizontal and vertical character-cell coordinates.</summary>
        public short X, Y;
        /// <summary>Convert dimensions used by this bounded test to the native COORD layout.</summary>
        /// <param name="x">Column or width in character cells.</param>
        /// <param name="y">Row or height in character cells.</param>
        public Coord(int x, int y) { X = (short)x; Y = (short)y; }
    }
    /// <summary>Inclusive window bounds in console coordinates.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        /// <summary>Inclusive column and row limits of the requested console window.</summary>
        public short Left, Top, Right, Bottom;
        /// <summary>Place a width-by-height test rectangle at the buffer origin.</summary>
        /// <param name="w">Width in character cells.</param>
        /// <param name="h">Height in character cells.</param>
        public Rect(int w, int h) { Left = Top = 0; Right = (short)(w - 1); Bottom = (short)(h - 1); }
    }
    /// <summary>Console screen buffer geometry, cursor and default attributes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Info
    {
        /// <summary>Screen-buffer size and current output cursor position.</summary>
        public Coord Size, Cursor;
        /// <summary>Default color and cell flags for this console.</summary>
        public ushort Attributes;
        /// <summary>Rectangle currently exposed by the console window.</summary>
        public Rect Window;
        /// <summary>Largest window dimensions the host reports for the current font.</summary>
        public Coord Maximum;
    }
    /// <summary>A Unicode console character and its original color and layout flags.</summary>
    [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode)]
    private struct Cell
    {
        /// <summary>UTF-16 character returned for the captured console cell.</summary>
        [FieldOffset(0)] public char Character;
        /// <summary>Foreground/background colors and leading or trailing cell flags.</summary>
        [FieldOffset(2)] public ushort Attributes;
    }
    /// <summary>A keyboard input record belonging to the private player test console.</summary>
    [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode)]
    private struct Input
    {
        // KEY_EVENT_RECORD fields retain the native offsets so the console receives one complete input event.
        /// <summary>Native INPUT_RECORD tag selecting a keyboard event.</summary>
        [FieldOffset(0)] public ushort Type;
        /// <summary>Win32 BOOL distinguishing key press from release.</summary>
        [FieldOffset(4)] public int Down;
        /// <summary>Number of repeats for this event.</summary>
        [FieldOffset(8)] public ushort Repeat;
        /// <summary>Virtual key code for Enter; ordinary text is supplied in Character.</summary>
        [FieldOffset(10)] public ushort Key;
        /// <summary>UTF-16 code unit supplied to the interactive player command.</summary>
        [FieldOffset(14)] public char Character;
        /// <summary>Modifier-state flags; scripted answers use no modifiers.</summary>
        [FieldOffset(16)] public uint Control;
    }
    /// <summary>Native startup information for a hidden, separate console.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Startup
    {
        // cb, reserved string, desktop and title are the STARTUPINFOW header.
        /// <summary>Size in bytes of the STARTUPINFOW structure.</summary>
        public int Size;
        // Optional STARTUPINFOW strings; no custom desktop or title is requested.
        /// <summary>Optional reserved, desktop and title pointers in STARTUPINFOW layout order.</summary>
        public string Reserved, Desktop, Title;
        // Initial geometry and display flags for this one private console.
        /// <summary>Native placement, geometry, text attributes and startup flags for the private console.</summary>
        public uint X, Y, Width, Height, Columns, Rows, Fill, Flags;
        // Window visibility and the native reserved/standard-handle fields.
        /// <summary>Initial show mode and length of the reserved area.</summary>
        public ushort Show, ReservedBytes;
        // Reserved buffer pointer followed by the three standard I/O handles.
        /// <summary>Reserved native buffer followed by standard input, output and error handles.</summary>
        public IntPtr ReservedPointer, Input, Output, Error;
    }
    /// <summary>Handles and identifiers for the command started by this test.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        /// <summary>Handles the test releases after the private command exits.</summary>
        public IntPtr Process, Thread;
        /// <summary>Native identifiers used to attach only to the command created by this scenario.</summary>
        public uint Id, ThreadId;
    }
    /// <summary>The font selected by Windows for the isolated console.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FontInfo
    {
        // Structure size passed in and font index returned by the console.
        /// <summary>Structure size in bytes and the returned console-font index.</summary>
        public uint Size, Index;
        // Dimensions of a character cell in pixels.
        /// <summary>Width and height of each console cell in pixels.</summary>
        public Coord CellSize;
        // GDI family and weight reported for the selected face.
        /// <summary>Font family flags and weight reported by the test console.</summary>
        public int Family, Weight;
        // Native fixed-size buffer containing the selected font face name.
        /// <summary>Fixed-size buffer receiving the current console font face.</summary>
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Face;
    }
    /// <summary>Creates the test-owned command interpreter without changing the desktop console.</summary>
    /// <param name="app">System command interpreter used by the isolated player fixture.</param>
    /// <param name="command">Mutable command line identifying the specific BAT and completion marker.</param>
    /// <param name="ps">Optional process security attributes; null uses the default descriptor.</param>
    /// <param name="ts">Optional thread security attributes; null uses the default descriptor.</param>
    /// <param name="inherit">Whether inheritable handles are passed into the child.</param>
    /// <param name="flags">Creation flags requesting a separate, initially suspended console process.</param>
    /// <param name="env">Optional child environment block; null inherits this fixture's settings.</param>
    /// <param name="cwd">Working directory of the candidate BAT.</param>
    /// <param name="start">Native startup settings for the private hidden console.</param>
    /// <param name="process">Receives the child process/thread handles and identifiers.</param>
    /// <returns>True when Windows created the specified test process; false leaves the native error.</returns>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateProcessW(string app, StringBuilder command, IntPtr ps, IntPtr ts, bool inherit, uint flags, IntPtr env, string cwd, ref Startup start, out ProcessInfo process);
    /// <summary>Attaches the test observer to its child console once initialization completes.</summary>
    /// <param name="process">Process ID of the test command that owns the console.</param>
    /// <returns>True once this observer is attached to that console.</returns>
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AttachConsole(uint process);
    /// <summary>Detaches the observer without terminating the child.</summary>
    /// <returns>True when this process successfully detached from its console.</returns>
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool FreeConsole();
    /// <summary>Opens the input or output device associated with the attached console.</summary>
    /// <param name="path">Console device to open in the test child.</param>
    /// <param name="access">Native rights requested for reading or injecting test input.</param>
    /// <param name="share">Sharing modes allowed while the console is attached.</param>
    /// <param name="security">Optional security descriptor for the console device.</param>
    /// <param name="creation">Open-existing disposition for the console device.</param>
    /// <param name="flags">Device open flags and attributes.</param>
    /// <param name="template">Unused template handle.</param>
    /// <returns>Console device handle, or the invalid handle value on failure.</returns>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    /// <summary>Returns the real geometry, cursor and text attributes.</summary>
    /// <param name="handle">Output handle of the attached test console.</param>
    /// <param name="info">Receives cursor, buffer and window geometry.</param>
    /// <returns>True when the console geometry was retrieved.</returns>
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetConsoleScreenBufferInfo(IntPtr handle, out Info info);
    /// <summary>Chooses a test buffer width in cells.</summary>
    /// <param name="handle">Private console output handle.</param>
    /// <param name="size">Requested character-cell dimensions of its backing buffer.</param>
    /// <returns>True when Windows accepted the new buffer dimensions.</returns>
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetConsoleScreenBufferSize(IntPtr handle, Coord size);
    /// <summary>Sets the test window rectangle within the private buffer.</summary>
    /// <param name="handle">Private console output handle.</param>
    /// <param name="absolute">True for absolute cell coordinates rather than a relative adjustment.</param>
    /// <param name="rect">Window rectangle with inclusive bounds.</param>
    /// <returns>True when the rectangle was accepted by the console.</returns>
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetConsoleWindowInfo(IntPtr handle, bool absolute, ref Rect rect);
    /// <summary>Reads character cells and their original display attributes.</summary>
    /// <param name="handle">Private test console output handle.</param>
    /// <param name="cells">Destination cells populated by Windows.</param>
    /// <param name="size">Dimensions of the destination cell buffer.</param>
    /// <param name="origin">First cell in the destination buffer.</param>
    /// <param name="rect">Requested source rectangle; receives the region actually read.</param>
    /// <returns>True if Windows copied the console-cell range.</returns>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool ReadConsoleOutputW(IntPtr handle, [Out] Cell[] cells, Coord size, Coord origin, ref Rect rect);
    /// <summary>Delivers a scripted player response to the isolated interactive product test.</summary>
    /// <param name="handle">Private test console input handle.</param>
    /// <param name="input">Key-down and key-up records generated for this answer.</param>
    /// <param name="length">Number of records to enqueue.</param>
    /// <param name="written">Receives the count Windows actually enqueued.</param>
    /// <returns>True if Windows accepted the write; the caller also checks the count.</returns>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool WriteConsoleInputW(IntPtr handle, Input[] input, uint length, out uint written);
    /// <summary>Retrieves font metadata to accompany the saved console observations.</summary>
    /// <param name="handle">Console output device under observation.</param>
    /// <param name="maximum">True for the maximum window; the test requests the current window.</param>
    /// <param name="font">Sized native structure receiving font and cell information.</param>
    /// <returns>True when font information was captured.</returns>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool GetCurrentConsoleFontEx(IntPtr handle, bool maximum, ref FontInfo font);
    /// <summary>Starts the suspended command after its dedicated console has been allocated.</summary>
    /// <param name="thread">Primary thread of the newly created test command.</param>
    /// <returns>Previous suspend count, or the uint maximum value on failure.</returns>
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint ResumeThread(IntPtr thread);
    /// <summary>Waits on the handle of the test child for a bounded interval.</summary>
    /// <param name="handle">Test-owned process handle whose exit is observed.</param>
    /// <param name="milliseconds">Maximum time to wait in milliseconds; zero probes without waiting.</param>
    /// <returns>Win32 wait status identifying exit, timeout or failure.</returns>
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    /// <summary>Retrieves the actual termination status of the test command.</summary>
    /// <param name="process">Handle of the private test command.</param>
    /// <param name="code">Receives the process exit code or STILL_ACTIVE.</param>
    /// <returns>True when Windows supplied the process status.</returns>
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeProcess(IntPtr process, out uint code);
    /// <summary>Releases a native process, thread or console-device handle.</summary>
    /// <param name="handle">Native handle previously acquired by this test.</param>
    /// <returns>True if Windows closed the supplied handle.</returns>
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    /// <summary>Strict UTF-8 encoding for test inputs and captured evidence.</summary>
    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    /// <summary>Converts a failed Win32 result into an exception with the failing test stage and native code.</summary>
    /// <param name="value">Native operation success, including any caller-checked count or identity.</param>
    /// <param name="stage">Name of the operation whose Windows error must be preserved.</param>
    /// <exception cref="Win32Exception">The native call or its required readback failed.</exception>
    private static void Require(bool value, string stage)
    {
        if (value) return;
        int code = Marshal.GetLastWin32Error();
        throw new Win32Exception(code, stage + " Win32=" + code + ": " + new Win32Exception(code).Message);
    }
    /// <summary>Captures the visible output through the cursor plus one trailing line.</summary>
    /// <param name="output">Private output device containing the current player display.</param>
    /// <param name="info">Receives the real buffer geometry associated with the returned cells.</param>
    /// <returns>Captured character and attribute cells in row-major order.</returns>
    private static Cell[] Read(IntPtr output, out Info info)
    {
        Require(GetConsoleScreenBufferInfo(output, out info), "GetConsoleScreenBufferInfo");
        int height = Math.Min(info.Size.Y, info.Cursor.Y + 2);
        var cells = new Cell[info.Size.X * height]; var rect = new Rect(info.Size.X, height);
        Require(ReadConsoleOutputW(output, cells, new Coord(info.Size.X, height), new Coord(0, 0), ref rect), "ReadConsoleOutputW");
        return cells;
    }
    /// <summary>Converts rows into readable text, skipping the trailing cells of double-width glyphs.</summary>
    /// <param name="cells">Raw console characters and width flags captured from Windows.</param>
    /// <param name="width">Number of cells per captured row.</param>
    /// <returns>Rows of visible text with wide-character trailing cells omitted.</returns>
    private static string Text(Cell[] cells, int width)
    {
        var result = new StringBuilder();
        for (int row = 0; row < cells.Length / width; ++row)
        {
            var line = new StringBuilder();
            for (int col = 0; col < width; ++col)
            {
                Cell cell = cells[row * width + col];
                if ((cell.Attributes & 0x200) != 0) continue;
                line.Append(cell.Character == '\0' ? ' ' : cell.Character);
            }
            result.AppendLine(line.ToString().TrimEnd());
        }
        return result.ToString();
    }
    /// <summary>Sends key-down and key-up pairs for the answer specified by the player test.</summary>
    /// <param name="input">Input device of the private player test console.</param>
    /// <param name="text">Player response sequence; newline characters are sent as carriage returns.</param>
    private static void Send(IntPtr input, string text)
    {
        text = text.Replace("\r\n", "\n").Replace('\n', '\r');
        var records = new List<Input>();
        foreach (char character in text)
        {
            var key = new Input { Type = 1, Down = 1, Repeat = 1, Character = character, Key = (ushort)(character == '\r' ? 13 : 0) };
            records.Add(key); key.Down = 0; records.Add(key);
        }
        uint written; Require(WriteConsoleInputW(input, records.ToArray(), (uint)records.Count, out written) && written == records.Count, "WriteConsoleInputW");
    }
    /// <summary>Renders captured cells for review using their recorded characters and foreground colors.</summary>
    /// <param name="path">PNG evidence destination under this case.</param>
    /// <param name="cells">Console cells containing characters and their original color attributes.</param>
    /// <param name="width">Captured buffer width measured in character cells.</param>
    private static void Image(string path, Cell[] cells, int width)
    {
        Color[] palette = { Color.Black, Color.DarkBlue, Color.DarkGreen, Color.DarkCyan, Color.DarkRed, Color.DarkMagenta, Color.Olive, Color.LightGray, Color.Gray, Color.Blue, Color.Lime, Color.Cyan, Color.Red, Color.Magenta, Color.Yellow, Color.White };
        int rows = cells.Length / width;
        using (var bitmap = new Bitmap(width * 10 + 24, rows * 20 + 24))
        using (Graphics graphics = Graphics.FromImage(bitmap))
        using (var latin = new Font("Consolas", 14, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var cjk = new Font("Microsoft JhengHei UI", 16, FontStyle.Regular, GraphicsUnit.Pixel))
        {
            graphics.Clear(Color.Black);
            for (int row = 0; row < rows; ++row) for (int col = 0; col < width; ++col)
            {
                Cell cell = cells[row * width + col]; if ((cell.Attributes & 0x200) != 0 || cell.Character <= ' ') continue;
                using (var brush = new SolidBrush(palette[cell.Attributes & 15]))
                    graphics.DrawString(cell.Character.ToString(), cell.Character > 127 ? cjk : latin, brush, 12 + col * 10, 12 + row * 20, StringFormat.GenericTypographic);
            }
            bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    /// <summary>Runs a single private-console scenario, records observed dimensions and returns a failure code on incomplete capture.</summary>
    /// <param name="args">BAT path, fixture root, evidence directory, width, answer file, completion marker file and color mode.</param>
    /// <returns>Zero after a complete readback and normal exit, or one with the failure details in the case directory.</returns>
    private static int Main(string[] args)
    {
        string root = args[2]; Directory.CreateDirectory(root);
        ProcessInfo child = new ProcessInfo(); IntPtr output = IntPtr.Zero, input = IntPtr.Zero; bool attached = false;
        try
        {
            string bat = Path.GetFullPath(args[0]), sandbox = Path.GetFullPath(args[1]); int width = int.Parse(args[3]);
            if (!File.ReadAllText(Path.Combine(sandbox, "fixture.json"), Utf8).Contains("HF1TW.SYNTHETIC.Player/1")) throw new InvalidOperationException("SyntheticFixtureRequired");
            Environment.SetEnvironmentVariable("HF1TW_GAME_ROOT", Path.Combine(sandbox, "Steam", "steamapps", "common", "House Flipper"));
            Environment.SetEnvironmentVariable("LOCALAPPDATA", Path.Combine(sandbox, "LocalData"));
            Environment.SetEnvironmentVariable("TEMP", Path.Combine(root, "temp")); Environment.SetEnvironmentVariable("TMP", Path.Combine(root, "temp")); Directory.CreateDirectory(Path.Combine(root, "temp"));
            Environment.SetEnvironmentVariable("NO_COLOR", args[6] == "plain" ? "1" : null);
            string cmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
            var start = new Startup { Size = Marshal.SizeOf(typeof(Startup)), Flags = 1, Show = 0 };
            var command = new StringBuilder("\"" + cmd + "\" /d /q /v:on /c \"\"" + bat + "\" & echo __HF1TW_CAPTURE_DONE__:!errorlevel!\"");
            File.WriteAllText(Path.Combine(root, "native-command.txt"), command.ToString(), Utf8);
            // Only a new hidden console is resized. Windows creates the console
            // during process initialization, so resume before attaching; tests
            // also verify that the player's own recorded width matches this one.
            const uint CreateNewConsole = 0x10, CreateSuspended = 0x4;
            Require(CreateProcessW(cmd, command, IntPtr.Zero, IntPtr.Zero, false, CreateNewConsole | CreateSuspended, IntPtr.Zero, Path.GetDirectoryName(bat), ref start, out child), "CreatePrivateConsole");
            Require(ResumeThread(child.Thread) != uint.MaxValue, "ResumePrivateCommand");
            FreeConsole(); int attachError = 0;
            for (int attempt = 0; attempt < 100 && !attached; ++attempt) { attached = AttachConsole(child.Id); if (!attached) { attachError = Marshal.GetLastWin32Error(); Thread.Sleep(25); } }
            if (!attached) { uint observedExit; GetExitCodeProcess(child.Process, out observedExit); throw new Win32Exception(attachError, "AttachPrivateConsole: nativeError=" + attachError + "; childExit=" + observedExit + ": " + new Win32Exception(attachError).Message); }
            output = CreateFileW("CONOUT$", 0xc0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            input = CreateFileW("CONIN$", 0xc0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            Require(output != new IntPtr(-1) && input != new IntPtr(-1), "OpenPrivateConsole");
            var small = new Rect(40, 20); Require(SetConsoleWindowInfo(output, true, ref small), "InitialPrivateWindow");
            Require(SetConsoleScreenBufferSize(output, new Coord(width, 500)), "PrivateBufferWidth");
            Info info; Require(GetConsoleScreenBufferInfo(output, out info), "PrivateWindowLimits");
            var window = new Rect(width, Math.Min(60, (int)info.Maximum.Y)); Require(SetConsoleWindowInfo(output, true, ref window), "PrivateWindowWidth");
            string end = File.ReadAllText(args[5], Utf8), answers = File.ReadAllText(args[4], Utf8); bool sent = false, complete = false;
            Cell[] captured = null; string text = ""; var watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 60000)
            {
                captured = Read(output, out info); text = Text(captured, info.Size.X);
                if (!sent && answers.Length > 0 && text.Contains("(Y/N)")) { Send(input, answers); sent = true; }
                if (text.Contains(end)) { complete = true; break; }
                if (WaitForSingleObject(child.Process, 0) == 0) break;
                Thread.Sleep(80);
            }
            if (!complete) throw new InvalidOperationException("PrivateConsoleCompletionNotObserved: " + text);
            File.WriteAllText(Path.Combine(root, "screen.txt"), text, Utf8);
            Image(Path.Combine(root, "buffer-render.png"), captured, info.Size.X);
            var rows = new List<object>(); var colors = new HashSet<int>();
            for (int row = 0; row < captured.Length / info.Size.X; ++row)
            {
                var chars = new char[info.Size.X]; var attributes = new ushort[info.Size.X];
                for (int col = 0; col < info.Size.X; ++col) { Cell cell = captured[row * info.Size.X + col]; chars[col] = cell.Character; attributes[col] = cell.Attributes; if (cell.Character > ' ') colors.Add(cell.Attributes & 15); }
                rows.Add(new { characters = new string(chars), attributes = attributes });
            }
            var font = new FontInfo { Size = (uint)Marshal.SizeOf(typeof(FontInfo)) }; Require(GetCurrentConsoleFontEx(output, false, ref font), "PrivateConsoleFont");
            // The retained /k result window is closed normally, using only the
            // private command's input. No process is killed or game executable run.
            Send(input, "exit\r");
            if (WaitForSingleObject(child.Process, 10000) != 0) throw new InvalidOperationException("PrivateCommandDidNotExitNormally");
            uint code; Require(GetExitCodeProcess(child.Process, out code), "PrivateCommandExitCode");
            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            File.WriteAllText(Path.Combine(root, "console.json"), serializer.Serialize(new { schema = "HF1TW.NativeConsoleCapture/1", boundary = "SYNTHETIC TEST ONLY; REAL WINDOWS CONSOLE BUFFER; NO GAME LAUNCH", entry = bat, requestedWidth = width, observedWidth = info.Window.Right - info.Window.Left + 1, bufferWidth = info.Size.X, font = font.Face, fontWidth = font.CellSize.X, fontHeight = font.CellSize.Y, colors = colors, rows = rows, exitCode = code, elapsedMs = watch.ElapsedMilliseconds, inputSent = sent, rendering = "buffer-render.png reconstructs captured character/color cells; not a desktop pixel screenshot" }), Utf8);
            return 0;
        }
        catch (Exception error) { File.WriteAllText(Path.Combine(root, "failure.original.log"), "privateCommandPid=" + child.Id + "; privateThreadId=" + child.ThreadId + Environment.NewLine + error.ToString(), Utf8); return 1; }
        finally { if (input != IntPtr.Zero && input != new IntPtr(-1)) CloseHandle(input); if (output != IntPtr.Zero && output != new IntPtr(-1)) CloseHandle(output); if (attached) FreeConsole(); if (child.Thread != IntPtr.Zero) CloseHandle(child.Thread); if (child.Process != IntPtr.Zero) CloseHandle(child.Process); }
    }
}
