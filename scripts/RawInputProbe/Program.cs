using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RawInputProbe;

internal static class Program
{
    private const int WhMouseLl = 14;
    private const int WmMouseMove = 0x0200;
    private const int WmInput = 0x00FF;
    private const int WmQuit = 0x0012;
    private const uint PmNoRemove = 0x0000;
    private const uint LlmhfInjected = 0x00000001;

    private static readonly nint HwndMessage = -3;
    private const uint RidInput = 0x10000003;
    private const uint RimTypeMouse = 0;
    private const ushort MouseMoveAbsolute = 0x0001;
    private const uint RidevInputsink = 0x00000100;
    private const uint RidevRemove = 0x00000001;

    private delegate nint HookProc(int code, nint wParam, nint lParam);
    private delegate nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam);

    private static HookProc? _hookProc;
    private static WndProc? _wndProc;
    private static nint _mouseHook;
    private static nint _messageHwnd;
    private static uint _threadId;
    private static long _rawCount;
    private static long _hookCount;
    private static int _lastHookX;
    private static int _lastHookY;
    private static bool _hasHookPos;

    public static int Main(string[] args)
    {
        var durationSeconds = 0;
        if (args.Length > 0 && int.TryParse(args[0], out var parsed) && parsed > 0)
        {
            durationSeconds = parsed;
        }

        Console.WriteLine("=== Raw Input + WH_MOUSE_LL Isolated Prototype ===");
        Console.WriteLine($"Process: {Environment.ProcessId} ({Environment.ProcessPath})");

        using var ready = new ManualResetEventSlim();
        Exception? startError = null;

        var thread = new Thread(() => RunLoop(ready, ex => startError = ex))
        {
            IsBackground = true,
            Name = "RawInputProbe.Loop"
        };
        thread.Start();
        ready.Wait();

        if (startError is not null)
        {
            Console.WriteLine($"FAILED to start probe: {startError}");
            return 1;
        }

        Console.WriteLine("Probe running (HWND_MESSAGE + RIDEV_INPUTSINK + WH_MOUSE_LL on same thread).");
        if (durationSeconds > 0)
        {
            Console.WriteLine($"Auto-stopping after {durationSeconds}s...");
            Thread.Sleep(TimeSpan.FromSeconds(durationSeconds));
        }
        else
        {
            Console.WriteLine("Move mouse in Desktop/Naraka. Press ENTER in this console to stop and clean up...");
            Console.ReadLine();
        }

        PostThreadMessage(_threadId, WmQuit, 0, 0);
        if (!thread.Join(TimeSpan.FromSeconds(3)))
        {
            Console.WriteLine("WARNING: Probe thread did not exit within 3s.");
        }

        Console.WriteLine($"Summary: RawInput events={Interlocked.Read(ref _rawCount)}, WH_MOUSE_LL events={Interlocked.Read(ref _hookCount)}");
        return 0;
    }

    private static void RunLoop(ManualResetEventSlim ready, Action<Exception> fail)
    {
        ushort classAtom = 0;
        nint module = GetModuleHandle(null);
        string className = $"RawInputProbe_{Environment.ProcessId}";

        try
        {
            PeekMessage(out _, 0, 0, 0, PmNoRemove);
            _threadId = GetCurrentThreadId();

            _hookProc = MouseHookCallback;
            _mouseHook = SetWindowsHookEx(WhMouseLl, _hookProc, module, 0);
            if (_mouseHook == 0)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "SetWindowsHookEx(WH_MOUSE_LL) failed.");
            }

            _wndProc = MessageWindowProc;
            var wc = new WndClassEx
            {
                CbSize = (uint)Marshal.SizeOf<WndClassEx>(),
                LpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                HInstance = module,
                LpszClassName = className
            };

            classAtom = RegisterClassEx(ref wc);
            if (classAtom == 0)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "RegisterClassEx failed.");
            }

            _messageHwnd = CreateWindowEx(0, className, "RawInputProbeWindow", 0, 0, 0, 0, 0, HwndMessage, 0, module, 0);
            if (_messageHwnd == 0)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateWindowEx(HWND_MESSAGE) failed.");
            }

            var rid = new[]
            {
                new RawInputDevice
                {
                    UsagePage = 0x01,
                    Usage = 0x02,
                    Flags = RidevInputsink,
                    HwndTarget = _messageHwnd
                }
            };

            if (!RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf<RawInputDevice>()))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "RegisterRawInputDevices(RIDEV_INPUTSINK) failed.");
            }

            // Verify re-registration / conflict check within the same process:
            uint count = 0;
            GetRegisteredRawInputDevices(null, ref count, (uint)Marshal.SizeOf<RawInputDevice>());
            Console.WriteLine($"[Init] Thread={_threadId}, Hwnd=0x{_messageHwnd:X}, Hook=0x{_mouseHook:X}, RegisteredRawDevicesInProcess={count}");
        }
        catch (Exception ex)
        {
            Cleanup(className, module, classAtom);
            fail(ex);
            ready.Set();
            return;
        }

        ready.Set();

        try
        {
            while (GetMessage(out var msg, 0, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        finally
        {
            Cleanup(className, module, classAtom);
        }
    }

    private static void Cleanup(string className, nint module, ushort classAtom)
    {
        var remove = new[]
        {
            new RawInputDevice
            {
                UsagePage = 0x01,
                Usage = 0x02,
                Flags = RidevRemove,
                HwndTarget = 0
            }
        };
        var removedRaw = RegisterRawInputDevices(remove, 1, (uint)Marshal.SizeOf<RawInputDevice>());
        var destroyed = _messageHwnd == 0 || DestroyWindow(_messageHwnd);
        _messageHwnd = 0;

        var unhooked = _mouseHook == 0 || UnhookWindowsHookEx(_mouseHook);
        _mouseHook = 0;

        if (classAtom != 0)
        {
            UnregisterClass(className, module);
        }

        Console.WriteLine($"[Cleanup] Thread={GetCurrentThreadId()}, RawRemoved={removedRaw}, WindowDestroyed={destroyed}, Unhooked={unhooked}");
    }

    private static nint MouseHookCallback(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && (int)wParam == WmMouseMove)
        {
            var data = Marshal.PtrToStructure<MouseHookData>(lParam);
            var injected = (data.Flags & LlmhfInjected) != 0;
            var dx = _hasHookPos ? data.Pt.X - _lastHookX : 0;
            var dy = _hasHookPos ? data.Pt.Y - _lastHookY : 0;
            _lastHookX = data.Pt.X;
            _lastHookY = data.Pt.Y;
            _hasHookPos = true;

            var n = Interlocked.Increment(ref _hookCount);
            if (n <= 15 || n % 10 == 0)
            {
                Console.WriteLine($"[WH_MOUSE_LL #{n}] fg='{GetForegroundLabel()}' pt=({data.Pt.X},{data.Pt.Y}) hookDelta=({dx},{dy}) injected={injected}");
            }
        }

        return CallNextHookEx(0, code, wParam, lParam);
    }

    private static nint MessageWindowProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == WmInput)
        {
            HandleRawInput(lParam);
        }

        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private static unsafe void HandleRawInput(nint hRawInput)
    {
        uint size = 0;
        var headerSize = (uint)Marshal.SizeOf<RawInputHeader>();
        if (GetRawInputData(hRawInput, RidInput, 0, ref size, headerSize) != 0 || size == 0)
        {
            return;
        }

        Span<byte> buffer = size <= 256 ? stackalloc byte[(int)size] : new byte[(int)size];
        fixed (byte* ptr = buffer)
        {
            if (GetRawInputData(hRawInput, RidInput, (nint)ptr, ref size, headerSize) != size)
            {
                return;
            }

            var raw = Marshal.PtrToStructure<RawInput>((nint)ptr);
            if (raw.Header.DwType != RimTypeMouse)
            {
                return;
            }

            var isAbsolute = (raw.Mouse.UsFlags & MouseMoveAbsolute) != 0;
            if (raw.Mouse.LastX == 0 && raw.Mouse.LastY == 0)
            {
                return;
            }

            var n = Interlocked.Increment(ref _rawCount);
            if (n <= 20 || n % 10 == 0)
            {
                Console.WriteLine($"[WM_INPUT    #{n}] fg='{GetForegroundLabel()}' dx={raw.Mouse.LastX} dy={raw.Mouse.LastY} usFlags=0x{raw.Mouse.UsFlags:X4} abs={isAbsolute} hDevice=0x{raw.Header.HDevice:X}");
            }
        }
    }

    private static string GetForegroundLabel()
    {
        var fg = GetForegroundWindow();
        if (fg == 0)
        {
            return "<none>";
        }

        GetWindowThreadProcessId(fg, out var pid);
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return pid.ToString();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseHookData
    {
        public Point Pt;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint Hwnd;
        public uint Message;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public Point Pt;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint CbSize;
        public uint Style;
        public nint LpfnWndProc;
        public int CbClsExtra;
        public int CbWndExtra;
        public nint HInstance;
        public nint HIcon;
        public nint HCursor;
        public nint HbrBackground;
        public string? LpszMenuName;
        public string LpszClassName;
        public nint HIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public nint HwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputHeader
    {
        public uint DwType;
        public uint DwSize;
        public nint HDevice;
        public nint WParam;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct RawMouse
    {
        [FieldOffset(0)] public ushort UsFlags;
        [FieldOffset(4)] public uint UlButtons;
        [FieldOffset(4)] public ushort UsButtonFlags;
        [FieldOffset(6)] public ushort UsButtonData;
        [FieldOffset(8)] public uint UlRawButtons;
        [FieldOffset(12)] public int LastX;
        [FieldOffset(16)] public int LastY;
        [FieldOffset(20)] public uint UlExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInput
    {
        public RawInputHeader Header;
        public RawMouse Mouse;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWindowsHookEx(int idHook, HookProc lpfn, nint hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(nint hhk);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Msg lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern bool PeekMessage(out Msg lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostThreadMessage(uint idThread, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassEx(ref WndClassEx lpwcx);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClass(string lpClassName, nint hInstance);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(nint hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint DefWindowProc(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices([In] RawInputDevice[] pRawInputDevices, uint uiNumDevices, uint cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRegisteredRawInputDevices([Out] RawInputDevice[]? pRawInputDevices, ref uint puiNumDevices, uint cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(nint hRawInput, uint uiCommand, nint pData, ref uint pcbSize, uint cbSizeHeader);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? lpModuleName);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
