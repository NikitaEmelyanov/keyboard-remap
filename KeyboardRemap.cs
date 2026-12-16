// KeyboardRemap.cs - Low-Level Keyboard Hook Daemon (WinForms, no stdin, no admin required)
// Compile: "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /t:winexe /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:KeyboardRemap.exe KeyboardRemap.cs

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Drawing;
using System.Windows.Forms;

class KeyboardRemap {
    const int WH_KEYBOARD_LL = 13;
    const int WM_KEYDOWN      = 0x0100;
    const int WM_KEYUP        = 0x0101;
    const int WM_SYSKEYDOWN   = 0x0104;

    const int VK_SHIFT        = 0x10;
    const int VK_CAPITAL      = 0x14;
    const int VK_BACK         = 0x08;
    const int VK_DELETE       = 0x2E;

    const int VK_SLASH        = 0x2F;
    const int VK_OEM_MINUS    = 0xBD;
    const int VK_OEM_PLUS     = 0xBB;
    const int VK_SEMICOLON    = 0x3B;
    const int VK_OEM_COMMA    = 0xBC;
    const int VK_OEM_PERIOD   = 0xBE;

    const int VK_CONTROL      = 0x11;
    const int VK_MENU         = 0x12;    // Alt

    [StructLayout(LayoutKind.Sequential)]
    struct KBDLLHOOKSTRUCT {
        public uint vkCode, scanCode, flags, time;
        public IntPtr dwExtraInfo;
    }

    delegate int LowLevelHookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet=CharSet.Auto, SetLastError=true)]
    static extern IntPtr SetWindowsHookEx(int idHook, LowLevelHookProc lpfn,
        IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll", SetLastError=true)]
    static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")]
    static extern int CallNextHookEx(IntPtr hhk, int nCode,
        IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")]
    static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")]
    static extern IntPtr GetKeyboardLayout(uint idThread);
    [DllImport("user32.dll")]
    static extern short GetKeyState(int vKey);
    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr lpdwProcessId);

    [Flags]
    enum KF : uint { Extended=1, KeyUp=2, ScanCode=8, Unicode=4 };

    // INPUT is a tagged union: on x64 sizeof(INPUT) is 40 (4 type + 4 pad + 32 union),
    // and SendInput rejects the call if cbSize is wrong. KEYBDINPUT overlays the union.
    [StructLayout(LayoutKind.Explicit)]
    struct INPUT {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public ushort wVk;
        [FieldOffset(10)] public ushort wScan;
        [FieldOffset(12)] public uint dwFlags;
        [FieldOffset(16)] public uint dwTime;
        [FieldOffset(24)] public IntPtr dwExtraInfo;
        // Tail padding to match the native MOUSEINPUT-sized union (40 bytes total).
        [FieldOffset(32)] public uint tail0;
        [FieldOffset(36)] public uint tail1;
    }

    [DllImport("user32.dll")]
    static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll", SetLastError=true)]
    static extern IntPtr ActivateKeyboardLayout(IntPtr hkl, uint f);

    [DllImport("user32.dll", SetLastError=true)]
    static extern IntPtr LoadKeyboardLayout(string pwszKLID, uint flags);

    [DllImport("user32.dll", SetLastError=true)]
    static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError=true)]
    static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;
    const uint KLF_ACTIVATE = 0x00000001;

    // Switch layout in the foreground window. ActivateKeyboardLayout alone only
    // affects the calling thread, which is why CapsLock changed case instead of language.
    static void SwitchLayoutForForeground(string klid, IntPtr target) {
        IntPtr hkl = LoadKeyboardLayout(klid, KLF_ACTIVATE);
        if (hkl == IntPtr.Zero) hkl = target;

        IntPtr hwnd = GetForegroundWindow();
        uint fgTid = hwnd != IntPtr.Zero
            ? GetWindowThreadProcessId(hwnd, IntPtr.Zero) : 0;
        uint myTid = GetCurrentThreadId();

        bool attached = false;
        if (fgTid != 0 && fgTid != myTid) {
            attached = AttachThreadInput(myTid, fgTid, true);
        }

        try {
            ActivateKeyboardLayout(hkl, 0);
            if (hwnd != IntPtr.Zero) {
                PostMessage(hwnd, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl);
            }
        }
        finally {
            if (attached) AttachThreadInput(myTid, fgTid, false);
        }
    }

    static readonly IntPtr RU = new IntPtr(0x00010419);
    static readonly IntPtr EN = new IntPtr(0x00000409);

    static LowLevelHookProc _proc;
    static IntPtr _hook = IntPtr.Zero;
    static volatile bool _blocked = false;
    static volatile int _lastVk = 0;
    static volatile int _blockTick = 0;
    static int _keyCount = 0;

    static void ArmBlock(int vk) {
        _lastVk = vk;
        _blockTick = Environment.TickCount;
        _blocked = true;
    }

    public static TextBox LogBox;

    [STAThread]
    static void Main() {
        try {
            Application.Run(new MainForm());
        }
        catch (Exception ex) {
            try {
                MessageBox.Show(ex.ToString(), "KeyboardRemap error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            } catch { }
        }
    }

    static readonly string LogPath = System.IO.Path.Combine(
        System.IO.Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location),
        "debug.log");

    static void FileLog(string msg) {
        try {
            System.IO.File.AppendAllText(LogPath,
                DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg + "\r\n");
        } catch { }
    }

    static void Log(string msg) {
        TextBox box = LogBox;
        if (box == null || box.IsDisposed) return;
        try {
            box.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + "\r\n");
        } catch { }
    }

    public static void AppendFileLog(string msg) { FileLog(msg); }

    [DllImport("user32.dll")]
    static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin,
        uint wMsgFilterMax);
    [DllImport("user32.dll")]
    static extern bool TranslateMessage(ref MSG lpMsg);
    [DllImport("user32.dll")]
    static extern IntPtr DispatchMessage(ref MSG lpMsg);
    [DllImport("user32.dll")]
    static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

    const uint WM_QUIT = 0x0012;

    [StructLayout(LayoutKind.Sequential)]
    struct MSG {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX, ptY;
    }

    static uint _hookThreadId = 0;
    static readonly ManualResetEvent _hookReady = new ManualResetEvent(false);

    // A low-level keyboard hook only delivers events to the thread that installed it,
    // and that thread must be pumping messages. WinForms' UI thread is busy with its own
    // loop, so the hook lives on a dedicated thread with a private message pump.
    public static bool InstallHook() {
        _proc = new LowLevelHookProc(HookCallback);
        _hookReady.Reset();

        Thread t = new Thread(HookThreadProc);
        t.IsBackground = true;
        t.Name = "KeyboardHookPump";
        t.SetApartmentState(ApartmentState.STA);
        t.Start();

        if (!_hookReady.WaitOne(3000)) {
            FileLog("Hook thread did not start in time");
            return false;
        }
        return _hook != IntPtr.Zero;
    }

    static void HookThreadProc() {
        try {
            _hookThreadId = GetCurrentThreadId();
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, IntPtr.Zero, 0);
            int err = Marshal.GetLastWin32Error();
            FileLog("hook thread id=" + _hookThreadId + " handle=" + _hook
                + (_hook == IntPtr.Zero ? " err=" + err : ""));
            _hookReady.Set();

            if (_hook == IntPtr.Zero) return;

            MSG msg;
            while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }

            FileLog("hook message loop ended");
            if (_hook != IntPtr.Zero) {
                UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
            }
        }
        catch (Exception ex) {
            FileLog("HOOK THREAD EXCEPTION: " + ex);
            _hookReady.Set();
        }
    }

    public static int LastError() { return Marshal.GetLastWin32Error(); }

    public static void RemoveHook() {
        if (_hookThreadId != 0) {
            PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            _hookThreadId = 0;
        }
    }

    static int HookCallback(int nCode, IntPtr wParam, IntPtr lParam) {
        try {
            return HookCallbackInner(nCode, wParam, lParam);
        }
        catch (Exception ex) {
            FileLog("HOOK EXCEPTION: " + ex);
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }
    }

    static int HookCallbackInner(int nCode, IntPtr wParam, IntPtr lParam) {
        if (nCode < 0)
            return CallNextHookEx(_hook, nCode, wParam, lParam);

        KBDLLHOOKSTRUCT kb = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
        uint wt = (uint)wParam.ToInt64();    // wParam carries the value itself, not a pointer
        bool down = (wt == WM_KEYDOWN || wt == WM_SYSKEYDOWN);
        bool up   = (wt == WM_KEYUP);
        bool shf  = (GetKeyState(VK_SHIFT) & 0x8000) != 0;
        bool ctl  = (GetKeyState(VK_CONTROL) & 0x8000) != 0;
        bool alt  = (GetKeyState(VK_MENU) & 0x8000) != 0;

        if (up && _blocked && kb.vkCode == _lastVk) {
            _blocked = false;
            _lastVk = 0;
        }
        // Safety net: if keyup never arrives (e.g. layout switch swallows it),
        // release the block after 300 ms instead of deadlocking the hook forever.
        if (_blocked && Environment.TickCount - _blockTick > 300) {
            _blocked = false;
            _lastVk = 0;
        }
        if (_blocked && !up)
            return CallNextHookEx(_hook, nCode, wParam, lParam);

        bool isRu = IsRussianLayoutActive();

        // Count every event so we can tell "hook goes silent" from "remap mismatch"
        if (down) _keyCount++;
        if (_keyCount <= 60) {
            IntPtr fg = GetForegroundWindow();
            uint ftid = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, IntPtr.Zero) : 0;
            IntPtr klFg = ftid != 0 ? GetKeyboardLayout(ftid) : IntPtr.Zero;
            IntPtr klCur = GetKeyboardLayout(0);
            FileLog("ev vk=0x" + kb.vkCode.ToString("X2") + " wt=0x" + wt.ToString("X2")
                + " ru=" + isRu + " sh=" + shf
                + " fgKl=0x" + ((long)klFg & 0xFFFF).ToString("X4")
                + " curKl=0x" + ((long)klCur & 0xFFFF).ToString("X4"));
        }

        // 1) CapsLock -> switch layout. The key itself is swallowed, so it never
        // toggles uppercase; language switching is handled by the app instead of
        // the system hotkey (Alt+Shift is disabled in the registry separately).
        if (kb.vkCode == VK_CAPITAL) {
            if (down) {
                ArmBlock(VK_CAPITAL);
                FileLog("ACTION CapsLock -> layout switch");
                SwitchLayoutForForeground(isRu ? "00000409" : "00010419", isRu ? EN : RU);
                Log("CapsLock -> " + (isRu ? "EN" : "RU"));
            }
            return 1;
        }

        // 2) Slash and question mark on BOTH layouts.
        // On the physical key left of the right Shift (vk 0xBF) RU layout gives
        // "." and shift gives ",", Make it produce "/" and "?" instead, so the
        // slash stays where it is on the English layout.
        if (down && kb.vkCode == 0xBF) {
            ArmBlock(0xBF);
            if (shf) {
                FileLog("ACTION 0xBF+shift -> question");
                Log("? (both layouts)");
                SendChar('?');
            } else {
                FileLog("ACTION 0xBF -> slash");
                Log("/ (both layouts)");
                SendChar('/');
            }
            return 1;
        }

        // 4) Shift+5 on RU -> :
        if (isRu && down && kb.vkCode == 0x35 && shf) {
            ArmBlock(0x35);
            FileLog("ACTION shift5 -> colon");
            Log("Shift+5 -> :");
            SendChar(':');
            return 1;
        }

        // 5) Shift+6 on RU -> ,
        if (isRu && down && kb.vkCode == 0x36 && shf) {
            ArmBlock(0x36);
            FileLog("ACTION shift6 -> comma");
            Log("Shift+6 -> ,");
            SendChar(',');
            return 1;
        }

        // 6) Shift+7 on RU -> .
        if (isRu && down && kb.vkCode == 0x37 && shf) {
            ArmBlock(0x37);
            FileLog("ACTION shift7 -> period");
            Log("Shift+7 -> .");
            SendChar('.');
            return 1;
        }

        // 7) Plain digits 1..0 on RU. The RU layout maps the top row to punctuation
        // (1->№, 2->-, 3->/, 4->", ...), so typing a number needs Shift. Insert the
        // real digit instead. Shift variants stay untouched: Shift+5/6/7 are remapped
        // above and Shift+1/2/3/4/0 keep their native RU symbols. Ctrl/Alt chords pass
        // through so app shortcuts (Ctrl+1, Alt+1) are not broken.
        if (isRu && down && !shf && !ctl && !alt) {
            int digitVk = kb.vkCode == 0x30 ? 10        // '0' -> VK 0x30
                : (kb.vkCode >= 0x31 && kb.vkCode <= 0x39)
                    ? (int)(kb.vkCode - 0x30)          // '1'..'9'
                    : 0;
            if (digitVk != 0) {
                ArmBlock((int)kb.vkCode);
                char digit = digitVk == 10 ? '0' : (char)('0' + digitVk);
                FileLog("ACTION digit " + digit);
                Log(digit + " (digits always on RU)");
                SendChar(digit);
                return 1;
            }
        }

        // 8) Ctrl+Backspace -> Delete on any layout.
        // Explorer does not treat a Delete typed right after Ctrl+Backspace as a
        // fresh command: its own Ctrl+Backspace handler consumed the key and still
        // holds Ctrl logically depressed, so Delete+Ctrl is "cut", not "delete file".
        // Drop a synthetic Ctrl keyup first; it is followed by a keydown immediately,
        // so Explorer never sees a standalone Ctrl release and Ctrl stays latched
        // for the Ctrl+C / Ctrl+Alt+C commands it already tracks.
        if (down && kb.vkCode == VK_BACK && ctl && !alt && !shf) {
            ArmBlock(VK_BACK);
            FileLog("ACTION ctrl+backspace -> delete");
            Log("Ctrl+Backspace -> Delete");
            SendVkUp(VK_CONTROL);
            SendVk(VK_DELETE);
            return 1;
        }

        // 9) Minus/Equals key: plain '-' and '=', shifted '_' and '+', same on both
        // layouts. Ctrl/Alt chords pass through so app shortcuts keep working.
        if (down && !ctl && !alt && (kb.vkCode == VK_OEM_MINUS || kb.vkCode == VK_OEM_PLUS)) {
            char c;
            if (kb.vkCode == VK_OEM_MINUS) c = shf ? '_' : '-';
            else                            c = shf ? '+' : '=';
            ArmBlock((int)kb.vkCode);
            FileLog("ACTION punctuation " + c);
            Log(c + " (both layouts)");
            SendChar(c);
            return 1;
        }

        // 10) Shift+digit on RU.
        if (isRu && down && shf) {
            char sym = '\0';
            switch (kb.vkCode) {
                case 0x31: sym = '!'; break;
                case 0x32: sym = '"'; break;
                case 0x33: sym = '\u2116'; break;    // №
                case 0x34: sym = '%'; break;
                case 0x39: sym = '('; break;
                case 0x30: sym = ')'; break;
                case 0x38: sym = ';'; break;
            }
            if (sym != '\0') {
                ArmBlock((int)kb.vkCode);
                FileLog("ACTION shift+" + (char)('0' + (kb.vkCode == 0x30 ? 0 : kb.vkCode - 0x30)) + " RU -> " + sym);
                Log("Shift+" + (kb.vkCode == 0x30 ? "0" : ((char)('0' + kb.vkCode - 0x30)).ToString()) + " -> " + sym);
                SendChar(sym);
                return 1;
            }
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    static bool IsRussianLayoutActive() {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd != IntPtr.Zero) {
            uint tid = GetWindowThreadProcessId(hwnd, IntPtr.Zero);
            if (tid != 0) {
                IntPtr kl = GetKeyboardLayout(tid);
                if (kl != IntPtr.Zero) return ((long)kl & 0xFFFF) == 0x0419;
            }
        }
        IntPtr kl2 = GetKeyboardLayout(0);
        return ((long)kl2 & 0xFFFF) == 0x0419;
    }

    // Emit a character as Unicode input. Independent of the active layout,
    // so no temporary layout switching is needed (that approach desynced state
    // and made later plain-period remaps stop matching).
    static void SendChar(char c) {
        INPUT[] inputs = new INPUT[2];
        inputs[0] = MakeUnicodeInput(c, 0);
        inputs[1] = MakeUnicodeInput(c, (uint)KF.KeyUp);
        uint sent = SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
        if (sent != 2) FileLog("SendInput failed, lastError=" + Marshal.GetLastWin32Error());
    }

    // Emit a virtual-key press (keydown + keyup). Used for Delete, which is an
    // action key rather than a character.
    static void SendVk(int vk) {
        INPUT[] inputs = new INPUT[2];
        inputs[0] = MakeVkInput(vk, 0);
        inputs[1] = MakeVkInput(vk, (uint)KF.KeyUp);
        uint sent = SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
        if (sent != 2) FileLog("SendInput(vk) failed, lastError=" + Marshal.GetLastWin32Error());
    }

    static void SendVkUp(int vk) {
        INPUT[] inputs = new INPUT[1];
        inputs[0] = MakeVkInput(vk, (uint)KF.KeyUp);
        uint sent = SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT)));
        if (sent != 1) FileLog("SendInput(vk up) failed, lastError=" + Marshal.GetLastWin32Error());
    }

    static INPUT MakeVkInput(int vk, uint extraFlags) {
        INPUT i = new INPUT();
        i.type = 1;                    // INPUT_KEYBOARD
        i.wVk = (ushort)vk;
        i.wScan = 0;
        i.dwFlags = extraFlags;
        i.dwTime = 0;
        i.dwExtraInfo = IntPtr.Zero;
        return i;
    }

    static INPUT MakeUnicodeInput(char c, uint extraFlags) {
        INPUT i = new INPUT();
        i.type = 1;                    // INPUT_KEYBOARD
        i.wVk = 0;
        i.wScan = c;
        i.dwFlags = (uint)KF.Unicode | extraFlags;
        i.dwTime = 0;
        i.dwExtraInfo = IntPtr.Zero;
        return i;
    }
}

class MainForm : Form {
    TextBox _log;

    public MainForm() {
        Text = "Keyboard Remap - STGMA";
        Width = 560;
        Height = 360;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(400, 240);

        Label info = new Label();
        info.Dock = DockStyle.Top;
        info.Height = 168;
        info.Padding = new Padding(10, 8, 10, 8);
        info.Font = new Font("Consolas", 9F);
        info.Text =
            "CapsLock     -> switch RU/EN (no uppercase)\r\n" +
            "/ ? key      -> / and ? on both layouts\r\n" +
            "1..0 RU      -> digits (Shift+1..0 native)\r\n" +
            "Ctrl+Backspace-> Delete (both layouts)\r\n" +
            "- = key      -> - _ = + (both layouts)\r\n" +
            "Shift+1..4 RU -> ! \" \u2116 %\r\n" +
            "Shift+8,9,0 RU-> ( )\r\n" +
            "Shift+5 RU   -> :\r\n" +
            "Shift+6 RU   -> ,\r\n" +
            "Shift+7 RU   -> .\r\n" +
            "\r\nClose this window to stop the daemon.";

        _log = new TextBox();
        _log.Multiline = true;
        _log.ScrollBars = ScrollBars.Vertical;
        _log.Dock = DockStyle.Fill;
        _log.ReadOnly = true;
        _log.Font = new Font("Consolas", 9F);
        _log.BackColor = Color.Black;
        _log.ForeColor = Color.LightGreen;

        Controls.Add(_log);
        Controls.Add(info);

        KeyboardRemap.LogBox = _log;

        Shown += OnShown;
        FormClosed += (s, e) => KeyboardRemap.RemoveHook();
    }

    void OnShown(object sender, EventArgs e) {
        if (KeyboardRemap.InstallHook()) {
            _log.AppendText("[OK] Hook installed. Try typing.\r\n");
            KeyboardRemap.AppendFileLog("[OK] Hook installed");
        } else {
            int err = KeyboardRemap.LastError();
            _log.AppendText("[FAILED] SetWindowsHookEx error " + err + "\r\n");
            KeyboardRemap.AppendFileLog("[FAILED] SetWindowsHookEx error " + err);
            _log.AppendText("If error 5: try Run as administrator.\r\n");
        }
    }
}