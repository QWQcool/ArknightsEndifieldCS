using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Endfield.Overlay.Win32;

public enum GameWindowStatus
{
    NotFound,
    Attached,
    MultipleInstances,
    Minimized,
}

public enum UipiStatus
{
    Unknown,
    Ok,
    Mismatch,
    Unverified,
}

public readonly record struct ProcessElevationInfo(
    bool QuerySucceeded,
    bool IsElevated,
    uint IntegrityRid,
    int Win32Error)
{
    public string IntegrityLabel
    {
        get
        {
            if (!QuerySucceeded)
                return "Unknown";

            return IntegrityRid switch
            {
                < 0x1000u => "Untrusted",
                < 0x2000u => "Low",
                < 0x2100u => "Medium",
                < 0x3000u => "MediumPlus",
                < 0x4000u => "High",
                _ => "System",
            };
        }
    }
}

public sealed record GameAttachResult(
    GameWindowStatus Status,
    nint Hwnd,
    uint Pid,
    ulong CreationTime,
    string RawExePath,
    string CanonicalExePath,
    int AllowedCandidateCount,
    int BlockedCandidateCount,
    bool UipiMismatch,
    ProcessElevationInfo SelfElevation,
    ProcessElevationInfo TargetElevation,
    string DiagnosticMessage,
    UipiStatus UipiStatus = UipiStatus.Unknown)
{
    public static readonly GameAttachResult Empty = new(
        GameWindowStatus.NotFound,
        nint.Zero,
        0,
        0,
        "",
        "",
        0,
        0,
        false,
        default,
        default,
        "未检测到 Endfield.exe 进程",
        UipiStatus.Unknown);
}

public static class WindowTracker
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000u;
    private const uint TOKEN_QUERY = 0x0008u;
    private const int TokenElevation = 20;
    private const int TokenIntegrityLevel = 25;
    private const int ERROR_ACCESS_DENIED = 5;
    private const int ERROR_INSUFFICIENT_BUFFER = 122;

    private const uint FILE_SHARE_READ = 0x1u;
    private const uint FILE_SHARE_WRITE = 0x2u;
    private const uint FILE_SHARE_DELETE = 0x4u;
    private const uint OPEN_EXISTING = 3u;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000u;
    private const uint FILE_NAME_NORMALIZED_VOLUME_DOS = 0x0u;
    private static readonly nint INVALID_HANDLE_VALUE = new(-1);

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TRANSPARENT = 0x00000020L;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_APPWINDOW = 0x00040000L;
    private const long WS_EX_LAYERED = 0x00080000L;

    private static readonly nint HWND_TOPMOST = new(-1);
    private static readonly nint HWND_NOTOPMOST = new(-2);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;
    private const int SW_SHOWNA = 8;

    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;

    private static readonly nint DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new(-4);

    public const int VK_INSERT = 0x2D;
    public const int VK_SHIFT = 0x10;
    public const int VK_CONTROL = 0x11;
    public const int VK_MENU = 0x12;
    public const int VK_F1 = 0x70;
    public const int VK_F2 = 0x71;
    public const int VK_F3 = 0x72;
    public const int VK_F4 = 0x73;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SID_AND_ATTRIBUTES
    {
        public nint Sid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_MANDATORY_LABEL
    {
        public SID_AND_ATTRIBUTES Label;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(
        uint dwDesiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle,
        uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint hObject);

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(
        nint hProcess,
        uint dwFlags,
        char[] lpExeName,
        ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(
        nint hProcess,
        out FILETIME lpCreationTime,
        out FILETIME lpExitTime,
        out FILETIME lpKernelTime,
        out FILETIME lpUserTime);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern nint CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        nint lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        nint hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint GetFinalPathNameByHandleW(
        nint hFile,
        char[] lpszFilePath,
        uint cchFilePath,
        uint dwFlags);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(
        nint ProcessHandle,
        uint DesiredAccess,
        out nint TokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(
        nint TokenHandle,
        int TokenInformationClass,
        nint TokenInformation,
        uint TokenInformationLength,
        out uint ReturnLength);

    [DllImport("advapi32.dll")]
    private static extern nint GetSidSubAuthorityCount(nint pSid);

    [DllImport("advapi32.dll")]
    private static extern nint GetSidSubAuthority(nint pSid, uint nSubAuthority);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClientToScreen(nint hWnd, ref POINT lpPoint);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern nint FindWindowW(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern nint GetWindowLongPtr64(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtr64(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(nint hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        nint hWnd,
        nint hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessDpiAwarenessContext(nint dpiContext);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessDPIAware();

    public static void EnablePerMonitorDpiV2()
    {
        try
        {
            if (SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2))
                return;
        }
        catch (EntryPointNotFoundException)
        {
        }
        catch (DllNotFoundException)
        {
        }

        try
        {
            SetProcessDPIAware();
        }
        catch
        {
        }
    }

    public static string NormalizeWin32Path(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "";

        var normalized = path.Trim().Replace('/', '\\');
        if (normalized.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            return @"\\" + normalized[@"\\?\UNC\".Length..];
        if (normalized.StartsWith(@"\\?\", StringComparison.Ordinal))
            return normalized[@"\\?\".Length..];
        return normalized;
    }

    public static string CanonicalizeFilePath(string rawPath)
    {
        var normalized = NormalizeWin32Path(rawPath);
        if (string.IsNullOrEmpty(normalized))
            return "";

        var handle = CreateFileW(
            normalized,
            0u,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            nint.Zero,
            OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS,
            nint.Zero);

        if (handle != nint.Zero && handle != INVALID_HANDLE_VALUE)
        {
            try
            {
                var buffer = new char[512];
                var len = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, FILE_NAME_NORMALIZED_VOLUME_DOS);
                if (len >= buffer.Length && len <= 32768)
                {
                    buffer = new char[len + 1];
                    len = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, FILE_NAME_NORMALIZED_VOLUME_DOS);
                }

                if (len > 0 && len < buffer.Length)
                    return NormalizeWin32Path(new string(buffer, 0, (int)len));
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        try
        {
            return NormalizeWin32Path(Path.GetFullPath(normalized));
        }
        catch
        {
            return normalized;
        }
    }

    public static UipiStatus EvaluateUipiStatus(ProcessElevationInfo self, ProcessElevationInfo target)
    {
        if (target.QuerySucceeded && self.QuerySucceeded)
        {
            if ((target.IsElevated && !self.IsElevated) || target.IntegrityRid > self.IntegrityRid)
                return UipiStatus.Mismatch;
            return UipiStatus.Ok;
        }

        if (!target.QuerySucceeded &&
            target.Win32Error == ERROR_ACCESS_DENIED &&
            self.QuerySucceeded &&
            !self.IsElevated)
        {
            return UipiStatus.Mismatch;
        }

        return UipiStatus.Unverified;
    }

    public static bool EvaluateUipiMismatch(ProcessElevationInfo self, ProcessElevationInfo target) =>
        EvaluateUipiStatus(self, target) == UipiStatus.Mismatch;

    public static ProcessElevationInfo QuerySelfElevation() => QueryElevationFromHandle(GetCurrentProcess());

    public static ProcessElevationInfo QueryProcessElevation(uint pid)
    {
        if (pid == 0)
            return new ProcessElevationInfo(false, false, 0, 0);

        var hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProcess == nint.Zero)
            return new ProcessElevationInfo(false, false, 0, Marshal.GetLastWin32Error());

        try
        {
            return QueryElevationFromHandle(hProcess);
        }
        finally
        {
            CloseHandle(hProcess);
        }
    }

    private static ProcessElevationInfo QueryElevationFromHandle(nint hProcess)
    {
        if (!OpenProcessToken(hProcess, TOKEN_QUERY, out var hToken))
            return new ProcessElevationInfo(false, false, 0, Marshal.GetLastWin32Error());

        try
        {
            var isElevated = false;
            var elevPtr = Marshal.AllocHGlobal(sizeof(uint));
            try
            {
                if (!GetTokenInformation(hToken, TokenElevation, elevPtr, sizeof(uint), out _))
                    return new ProcessElevationInfo(false, false, 0, Marshal.GetLastWin32Error());

                isElevated = Marshal.ReadInt32(elevPtr) != 0;
            }
            finally
            {
                Marshal.FreeHGlobal(elevPtr);
            }

            uint integrityRid = 0;
            var integrityErr = 0;
            var integrityQueried = false;
            GetTokenInformation(hToken, TokenIntegrityLevel, nint.Zero, 0, out var labelLen);
            if (labelLen >= (uint)Marshal.SizeOf<TOKEN_MANDATORY_LABEL>())
            {
                var labelPtr = Marshal.AllocHGlobal((int)labelLen);
                try
                {
                    if (GetTokenInformation(hToken, TokenIntegrityLevel, labelPtr, labelLen, out _))
                    {
                        var label = Marshal.PtrToStructure<TOKEN_MANDATORY_LABEL>(labelPtr);
                        if (label.Label.Sid != nint.Zero)
                        {
                            var countPtr = GetSidSubAuthorityCount(label.Label.Sid);
                            if (countPtr != nint.Zero)
                            {
                                var count = Marshal.ReadByte(countPtr);
                                if (count > 0)
                                {
                                    var ridPtr = GetSidSubAuthority(label.Label.Sid, (uint)(count - 1));
                                    if (ridPtr != nint.Zero)
                                    {
                                        integrityRid = unchecked((uint)Marshal.ReadInt32(ridPtr));
                                        integrityQueried = true;
                                    }
                                }
                            }
                        }
                    }
                    else
                    {
                        integrityErr = Marshal.GetLastWin32Error();
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(labelPtr);
                }
            }
            else
            {
                integrityErr = Marshal.GetLastWin32Error();
            }

            if (!integrityQueried)
                return new ProcessElevationInfo(false, isElevated, 0, integrityErr != 0 ? integrityErr : ERROR_INSUFFICIENT_BUFFER);

            return new ProcessElevationInfo(true, isElevated, integrityRid, 0);
        }
        finally
        {
            CloseHandle(hToken);
        }
    }

    private static bool TryQueryProcessIdentity(
        uint pid,
        out string rawPath,
        out string canonicalPath,
        out ulong creationTime,
        out int win32Error)
    {
        rawPath = "";
        canonicalPath = "";
        creationTime = 0;
        win32Error = 0;

        var hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProcess == nint.Zero)
        {
            win32Error = Marshal.GetLastWin32Error();
            return false;
        }

        try
        {
            var bufSize = 512;
            while (bufSize <= 32768)
            {
                var buffer = new char[bufSize];
                var len = (uint)buffer.Length;
                if (QueryFullProcessImageNameW(hProcess, 0, buffer, ref len))
                {
                    rawPath = NormalizeWin32Path(new string(buffer, 0, (int)len));
                    break;
                }

                var err = Marshal.GetLastWin32Error();
                if (err != ERROR_INSUFFICIENT_BUFFER)
                {
                    win32Error = err;
                    return false;
                }

                bufSize *= 2;
            }

            if (string.IsNullOrEmpty(rawPath))
            {
                win32Error = ERROR_INSUFFICIENT_BUFFER;
                return false;
            }

            if (GetProcessTimes(hProcess, out var ftCreate, out _, out _, out _))
                creationTime = ((ulong)ftCreate.dwHighDateTime << 32) | ftCreate.dwLowDateTime;

            canonicalPath = CanonicalizeFilePath(rawPath);
            return true;
        }
        finally
        {
            CloseHandle(hProcess);
        }
    }

    private sealed record CandidateInfo(
        uint Pid,
        nint Hwnd,
        string RawPath,
        string CanonicalPath,
        ulong CreationTime);

    public static GameAttachResult ScanAndVerifyTarget(GameAttachResult? current)
    {
        var selfPid = (uint)Environment.ProcessId;
        var selfElevation = QuerySelfElevation();
        var candidatePids = new HashSet<uint>();
        var candidateHwnds = new Dictionary<uint, nint>();

        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName("Endfield");
        }
        catch
        {
            processes = [];
        }

        try
        {
            foreach (var proc in processes)
            {
                try
                {
                    var pid = (uint)proc.Id;
                    if (pid == 0 || pid == selfPid)
                        continue;

                    if (candidatePids.Add(pid))
                        candidateHwnds[pid] = proc.MainWindowHandle;
                }
                catch
                {
                }
            }
        }
        finally
        {
            foreach (var proc in processes)
            {
                proc.Dispose();
            }
        }

        var allowed = new List<CandidateInfo>();
        var unverifiedCount = 0;
        var lastUnverifiedError = 0;

        if (candidatePids.Count == 0)
        {
            var fallback = FindWindowW("UnityWndClass", null);
            if (fallback != nint.Zero && IsWindow(fallback))
            {
                GetWindowThreadProcessId(fallback, out var fallbackPid);
                if (fallbackPid != 0 && fallbackPid != selfPid)
                {
                    if (TryQueryProcessIdentity(fallbackPid, out var fbRaw, out var fbCanon, out var fbCreate, out _))
                    {
                        var isEndfieldExe =
                            string.Equals(Path.GetFileName(fbRaw), "Endfield.exe", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(Path.GetFileName(fbCanon), "Endfield.exe", StringComparison.OrdinalIgnoreCase);
                        if (isEndfieldExe && candidatePids.Add(fallbackPid))
                            candidateHwnds[fallbackPid] = fallback;
                    }
                }
            }
        }

        foreach (var pid in candidatePids)
        {
            if (!TryQueryProcessIdentity(pid, out var rawPath, out var canonicalPath, out var creationTime, out var idErr))
            {
                unverifiedCount++;
                lastUnverifiedError = idErr;
                continue;
            }

            var hwnd = candidateHwnds.TryGetValue(pid, out var foundHwnd) ? foundHwnd : nint.Zero;
            if (hwnd != nint.Zero)
            {
                if (!IsWindow(hwnd))
                {
                    hwnd = nint.Zero;
                }
                else
                {
                    GetWindowThreadProcessId(hwnd, out var hwndPid);
                    if (hwndPid != pid)
                        hwnd = nint.Zero;
                }
            }

            if (hwnd == nint.Zero &&
                current is not null &&
                current.Hwnd != nint.Zero &&
                current.Pid == pid &&
                current.CreationTime == creationTime &&
                IsWindow(current.Hwnd))
            {
                GetWindowThreadProcessId(current.Hwnd, out var curHwndPid);
                if (curHwndPid == pid)
                    hwnd = current.Hwnd;
            }

            allowed.Add(new CandidateInfo(pid, hwnd, rawPath, canonicalPath, creationTime));
        }

        var totalCandidates = allowed.Count + unverifiedCount;
        if (totalCandidates > 1)
        {
            var multiMsg = unverifiedCount > 0
                ? $"检测到 {totalCandidates} 个 Endfield.exe 实例（含 {unverifiedCount} 个无法验证身份，Win32={lastUnverifiedError}），请仅保留一个"
                : $"检测到 {allowed.Count} 个 Endfield.exe 实例，请仅保留一个";
            var multiUipiStatus = unverifiedCount > 0
                ? EvaluateUipiStatus(selfElevation, new ProcessElevationInfo(false, false, 0, lastUnverifiedError))
                : UipiStatus.Unknown;
            return new GameAttachResult(
                GameWindowStatus.MultipleInstances,
                nint.Zero,
                0,
                0,
                "",
                "",
                allowed.Count,
                unverifiedCount,
                multiUipiStatus == UipiStatus.Mismatch,
                selfElevation,
                unverifiedCount > 0 ? new ProcessElevationInfo(false, false, 0, lastUnverifiedError) : default,
                multiMsg,
                multiUipiStatus);
        }

        if (allowed.Count == 0)
        {
            if (unverifiedCount > 0)
            {
                var failedElev = new ProcessElevationInfo(false, false, 0, lastUnverifiedError);
                var unverifiedUipiStatus = EvaluateUipiStatus(selfElevation, failedElev);
                var unverifiedMismatch = unverifiedUipiStatus == UipiStatus.Mismatch;
                var msg = unverifiedMismatch
                    ? $"检测到 Endfield.exe 但拒绝访问 (Win32={lastUnverifiedError})，疑似存在 UIPI 权限不匹配"
                    : $"检测到 {unverifiedCount} 个无法验证身份的 Endfield.exe (Win32={lastUnverifiedError})";
                return new GameAttachResult(
                    GameWindowStatus.NotFound,
                    nint.Zero,
                    0,
                    0,
                    "",
                    "",
                    0,
                    unverifiedCount,
                    unverifiedMismatch,
                    selfElevation,
                    failedElev,
                    msg,
                    unverifiedUipiStatus);
            }

            return new GameAttachResult(
                GameWindowStatus.NotFound,
                nint.Zero,
                0,
                0,
                "",
                "",
                0,
                0,
                false,
                selfElevation,
                default,
                "未检测到 Endfield.exe 进程",
                UipiStatus.Unknown);
        }

        var target = allowed[0];
        var targetElevation = QueryProcessElevation(target.Pid);
        var uipiStatus = EvaluateUipiStatus(selfElevation, targetElevation);
        var uipiMismatch = uipiStatus == UipiStatus.Mismatch;

        if (target.Hwnd == nint.Zero || !IsWindow(target.Hwnd))
        {
            return new GameAttachResult(
                GameWindowStatus.NotFound,
                nint.Zero,
                target.Pid,
                target.CreationTime,
                target.RawPath,
                target.CanonicalPath,
                1,
                0,
                uipiMismatch,
                selfElevation,
                targetElevation,
                $"检测到 Endfield.exe (PID={target.Pid})，等待主窗口初始化",
                uipiStatus);
        }

        // Anti-PID-reuse check: rebuild cleanly if hwnd stayed the same while PID or creation time changed.
        if (current is not null &&
            current.Hwnd == target.Hwnd &&
            (current.Pid != target.Pid || current.CreationTime != target.CreationTime))
        {
            targetElevation = QueryProcessElevation(target.Pid);
            uipiStatus = EvaluateUipiStatus(selfElevation, targetElevation);
            uipiMismatch = uipiStatus == UipiStatus.Mismatch;
        }

        if (IsIconic(target.Hwnd))
        {
            return new GameAttachResult(
                GameWindowStatus.Minimized,
                target.Hwnd,
                target.Pid,
                target.CreationTime,
                target.RawPath,
                target.CanonicalPath,
                1,
                0,
                uipiMismatch,
                selfElevation,
                targetElevation,
                $"游戏窗口已最小化 (PID={target.Pid})",
                uipiStatus);
        }

        var diag = uipiStatus switch
        {
            UipiStatus.Mismatch => $"已附着 Endfield.exe (PID={target.Pid}，存在 UIPI 权限差异)",
            UipiStatus.Unverified => $"已附着 Endfield.exe (PID={target.Pid}，权限状态无法验证 Win32={targetElevation.Win32Error})",
            _ => $"已附着 Endfield.exe (PID={target.Pid})",
        };

        return new GameAttachResult(
            GameWindowStatus.Attached,
            target.Hwnd,
            target.Pid,
            target.CreationTime,
            target.RawPath,
            target.CanonicalPath,
            1,
            0,
            uipiMismatch,
            selfElevation,
            targetElevation,
            diag,
            uipiStatus);
    }

    public static nint FindGameWindow()
    {
        var r = ScanAndVerifyTarget(null);
        return r.Status is GameWindowStatus.Attached or GameWindowStatus.Minimized ? r.Hwnd : nint.Zero;
    }

    public static bool TryGetClientBounds(nint hwnd, out Rectangle bounds)
    {
        bounds = Rectangle.Empty;
        if (hwnd == nint.Zero || !IsWindow(hwnd) || IsIconic(hwnd))
            return false;

        if (!GetClientRect(hwnd, out var rc))
            return false;

        var width = rc.Right - rc.Left;
        var height = rc.Bottom - rc.Top;
        if (width <= 0 || height <= 0)
            return false;

        var topLeft = new POINT { X = rc.Left, Y = rc.Top };
        if (!ClientToScreen(hwnd, ref topLeft))
            return false;

        bounds = new Rectangle(topLeft.X, topLeft.Y, width, height);
        return true;
    }

    public static Rectangle GetPrimaryMonitorBounds()
    {
        var w = GetSystemMetrics(SM_CXSCREEN);
        var h = GetSystemMetrics(SM_CYSCREEN);
        if (w <= 0 || h <= 0)
            return new Rectangle(0, 0, 1280, 720);
        return new Rectangle(0, 0, w, h);
    }

    public static void SetToolWindowStyle(nint hwnd)
    {
        if (hwnd == nint.Zero || !IsWindow(hwnd))
            return;

        var current = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        var updated = (current | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new nint(updated));
        SetWindowPos(
            hwnd,
            nint.Zero,
            0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    public static bool EnsureTopMost(nint hwnd)
    {
        if (hwnd == nint.Zero || !IsWindow(hwnd))
            return false;

        return SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public static bool ClearTopMost(nint hwnd)
    {
        if (hwnd == nint.Zero || !IsWindow(hwnd))
            return false;

        return SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public static bool EnsureClickThrough(nint hwnd)
    {
        if (hwnd == nint.Zero || !IsWindow(hwnd))
            return false;

        var current = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        if ((current & WS_EX_TRANSPARENT) != 0 && (current & WS_EX_LAYERED) != 0)
            return true;

        var updated = current | WS_EX_TRANSPARENT | WS_EX_LAYERED;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new nint(updated));
        return true;
    }

    public static bool TryActivateExistingOverlayWindow(string windowTitle)
    {
        if (string.IsNullOrWhiteSpace(windowTitle))
            return false;

        try
        {
            var existing = FindWindowW(null, windowTitle);
            if (existing == nint.Zero || !IsWindow(existing))
                return false;

            GetWindowThreadProcessId(existing, out var existingPid);
            if (existingPid == 0 || existingPid == (uint)Environment.ProcessId)
                return false;

            ShowWindow(existing, SW_SHOWNA);
            SetForegroundWindow(existing);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsKeyDown(int vKey) => (GetAsyncKeyState(vKey) & 0x8000) != 0;

    public static bool HasModifierKeyDown() =>
        IsKeyDown(VK_CONTROL) || IsKeyDown(VK_MENU) || IsKeyDown(VK_SHIFT);

    public static bool IsForegroundMatching(nint targetHwnd, nint overlayHwnd)
    {
        var fg = GetForegroundWindow();
        if (fg == nint.Zero)
            return false;
        return (targetHwnd != nint.Zero && fg == targetHwnd) ||
               (overlayHwnd != nint.Zero && fg == overlayHwnd);
    }

    private static long GetWindowLongPtr(nint hWnd, int nIndex) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : GetWindowLong32(hWnd, nIndex);

    private static nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong) =>
        IntPtr.Size == 8
            ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong)
            : new nint(SetWindowLong32(hWnd, nIndex, unchecked((int)dwNewLong)));
}

public sealed class KeyTracker
{
    private readonly Dictionary<int, bool> _previousState = new();
    private readonly HashSet<int> _latchedPresses = new();

    public bool WasPressed(int vKey) => UpdateKey(vKey, WindowTracker.IsKeyDown(vKey));

    public bool UpdateKey(int vKey, bool isDown)
    {
        var hadPrev = _previousState.TryGetValue(vKey, out var wasDown);
        _previousState[vKey] = isDown;
        return isDown && (!hadPrev || !wasDown);
    }

    public void PrimeKey(int vKey, bool isDown)
    {
        _previousState[vKey] = isDown;
        _latchedPresses.Remove(vKey);
    }

    public bool SampleWithLatch(int vKey, bool isDown, bool allowLatch)
    {
        var pressed = UpdateKey(vKey, isDown);
        if (pressed && allowLatch)
        {
            _latchedPresses.Add(vKey);
            return true;
        }

        return false;
    }

    public bool ConsumePressed(int vKey, bool isDown, bool allowTrigger)
    {
        var pressedNow = UpdateKey(vKey, isDown);
        var hadLatched = _latchedPresses.Remove(vKey);
        return allowTrigger && (pressedNow || hadLatched);
    }

    public void ClearLatched() => _latchedPresses.Clear();
}
