using System.IO.MemoryMappedFiles;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Endfield.Overlay.Bridge;

public enum BridgeInitPhase : uint
{
    None = 0,
    Starting = 1,
    ShmMapped = 2,
    TcpListening = 3,
    HooksInstalling = 4,
    Ready = 5,
    Degraded = 6,
    Failed = 7,
}

public enum BridgeErrorCode : uint
{
    Ok = 0,
    DuplicateMutex = 1,
    ShmFail = 2,
    TcpThreadFail = 3,
    TcpBindFail = 4,
    MissingLateUpdate = 5,
    PartialHooks = 6,
}

public enum ShmReadStatus
{
    NotFound,
    Ok,
    WaitingFirstFrame,
    SeqlockContended,
    BadMagic,
    VersionMismatch,
    AccessDenied,
    PidMismatch,
    StaleFrame,
    Detached,
}

public static class BridgeDiagnostics
{
    public static string FormatPhase(uint phase) => phase switch
    {
        (uint)BridgeInitPhase.None => "未启动",
        (uint)BridgeInitPhase.Starting => "初始化中",
        (uint)BridgeInitPhase.ShmMapped => "共享内存已映射",
        (uint)BridgeInitPhase.TcpListening => "TCP监听中",
        (uint)BridgeInitPhase.HooksInstalling => "安装Hook中",
        (uint)BridgeInitPhase.Ready => "就绪",
        (uint)BridgeInitPhase.Degraded => "降级运行",
        (uint)BridgeInitPhase.Failed => "初始化失败",
        _ => $"未知({phase})",
    };

    public static string FormatError(uint code) => code switch
    {
        (uint)BridgeErrorCode.Ok => "无错误",
        (uint)BridgeErrorCode.DuplicateMutex => "重复实例互斥锁",
        (uint)BridgeErrorCode.ShmFail => "共享内存创建失败",
        (uint)BridgeErrorCode.TcpThreadFail => "TCP线程创建失败",
        (uint)BridgeErrorCode.TcpBindFail => "TCP端口绑定失败",
        (uint)BridgeErrorCode.MissingLateUpdate => "缺少LateUpdate Hook",
        (uint)BridgeErrorCode.PartialHooks => "部分Hook安装失败",
        _ => $"未知错误({code})",
    };

    public static int CountBits(uint mask) => BitOperations.PopCount(mask);
}

[Flags]
public enum BridgeFlags : uint
{
    None = 0,
    InGameplay = 1u << 0,
    CameraValid = 1u << 1,
    PlayerValid = 1u << 2,
    FlyEnabled = 1u << 3,
    InfDash = 1u << 4,
    NoCd = 1u << 5,
    NoCost = 1u << 6,
    TimeScaleActive = 1u << 7,
    DamageMultActive = 1u << 8,
    InfUlt = 1u << 9,
    InfAtb = 1u << 10,
    CameraSensActive = 1u << 11,
    NoDither = 1u << 12,
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public unsafe struct BridgeSnapshot
{
    public const uint ExpectedMagic = 0x45464253u; // "EFBS"
    public const uint ExpectedVersion = 3u;
    public const uint DefaultExpectedHookMask = 0x1FFFu;
    public const int ExpectedSize = 256;
    public const string MapName = @"Local\EndfieldBridgeSnapV1";

    public uint Magic;                  // Offset 0
    public uint Version;                // Offset 4
    public uint Seq;                    // Offset 8  (seqlock: odd=writing, even=stable)
    public uint Flags;                  // Offset 12 (BridgeFlags)
    public int ScreenWidth;             // Offset 16
    public int ScreenHeight;            // Offset 20
    public fixed float ViewMatrix[16];  // Offset 24  (64B, column-major Unity worldToCameraMatrix)
    public fixed float ProjMatrix[16];  // Offset 88  (64B, column-major Unity projectionMatrix)
    public fixed float CamPos[3];       // Offset 152 (12B)
    public fixed float CamFwd[3];       // Offset 164 (12B)
    public fixed float CamRight[3];     // Offset 176 (12B)
    public fixed float PlayerPos[3];    // Offset 188 (12B)
    public float TimeScale;             // Offset 200 (4B)
    public float SpeedMult;             // Offset 204 (4B)
    public float FlySpeed;              // Offset 208 (4B)
    public float Fov;                   // Offset 212 (4B)
    public ulong FrameCounter;          // Offset 216 (8B)
    public ulong TimestampMs;           // Offset 224 (8B)
    public uint InitPhase;              // Offset 232 (4B)
    public uint HookMask;               // Offset 236 (4B)
    public uint ExpectedHookMask;       // Offset 240 (4B)
    public uint LastErrorCode;          // Offset 244 (4B)
    public uint HostPid;                // Offset 248 (4B)
    public float DamageMult;            // Offset 252 (4B)

    public readonly bool HasFlag(BridgeFlags flag) => (Flags & (uint)flag) != 0;
}

public sealed class SharedMemoryReader : IDisposable
{
    public const long DefaultMaxStaleMs = 3000;
    private const long RetryOpenIntervalMs = 500;
    private const int MaxSeqlockRetries = 3;
    private const ulong FutureClockToleranceMs = 5000;

    private MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _accessor;
    private long _nextOpenAttemptTick;
    private uint _trackedHostPid;
    private uint _lastSeenSeq;
    private ulong _lastSeenFrameCounter;
    private ulong _lastSeenTimestampMs;
    private long _lastProgressLocalTick;
    private bool _hasObservedFrame;
    private bool _disposed;

    public bool IsOpen => _accessor is not null;
    public ShmReadStatus LastStatus { get; private set; } = ShmReadStatus.NotFound;
    public uint ObservedVersion { get; private set; }
    public uint ObservedMagic { get; private set; }
    public uint ObservedHostPid { get; private set; }
    public long LastFrameAgeMs { get; private set; } = -1;

    public static ShmReadStatus ValidateFrameFreshness(
        uint hostPid,
        uint expectedHostPid,
        ulong timestampMs,
        ulong nowTickMs,
        long msSinceLastProgress,
        long maxStaleMs,
        out long frameAgeMs)
    {
        frameAgeMs = -1;
        if (hostPid == 0 || (expectedHostPid != 0 && hostPid != expectedHostPid))
            return ShmReadStatus.PidMismatch;

        if (timestampMs == 0)
            return ShmReadStatus.StaleFrame;

        if (timestampMs > nowTickMs)
        {
            var ahead = timestampMs - nowTickMs;
            if (ahead > FutureClockToleranceMs)
                return ShmReadStatus.StaleFrame;
            frameAgeMs = 0;
        }
        else
        {
            var age = nowTickMs - timestampMs;
            frameAgeMs = age > long.MaxValue ? long.MaxValue : (long)age;
        }

        if (maxStaleMs > 0 && (frameAgeMs > maxStaleMs || msSinceLastProgress > maxStaleMs))
            return ShmReadStatus.StaleFrame;

        return ShmReadStatus.Ok;
    }

    public void Reset(ShmReadStatus status = ShmReadStatus.Detached)
    {
        CloseMapping();
        ObservedMagic = 0;
        ObservedVersion = 0;
        ObservedHostPid = 0;
        LastFrameAgeMs = -1;
        ResetFreshnessTracking();
        _nextOpenAttemptTick = 0;
        LastStatus = status;
    }

    public unsafe bool Read(out BridgeSnapshot snap, uint expectedHostPid = 0, long maxStaleMs = DefaultMaxStaleMs)
    {
        snap = default;
        if (_disposed)
            return false;

        var nowTick = Environment.TickCount64;
        if (_accessor is null)
        {
            if (nowTick < _nextOpenAttemptTick)
                return false;

            _nextOpenAttemptTick = nowTick + RetryOpenIntervalMs;
            TryOpen();
            if (_accessor is null)
                return false;
        }

        byte* ptr = null;
        var shouldCloseMapping = false;
        try
        {
            _accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
            if (ptr == null)
            {
                LastStatus = ShmReadStatus.NotFound;
                return false;
            }

            for (var attempt = 0; attempt < MaxSeqlockRetries; attempt++)
            {
                var seq1 = Volatile.Read(ref *(uint*)(ptr + 8));
                if (seq1 == 0 || (seq1 & 1u) != 0)
                {
                    LastStatus = ShmReadStatus.WaitingFirstFrame;
                    return false;
                }

                Thread.MemoryBarrier();

                BridgeSnapshot local = default;
                Buffer.MemoryCopy(ptr, &local, BridgeSnapshot.ExpectedSize, BridgeSnapshot.ExpectedSize);

                Thread.MemoryBarrier();

                var seq2 = Volatile.Read(ref *(uint*)(ptr + 8));
                if (seq1 == seq2)
                {
                    ObservedMagic = local.Magic;
                    ObservedVersion = local.Version;
                    ObservedHostPid = local.HostPid;

                    if (local.Magic != BridgeSnapshot.ExpectedMagic)
                    {
                        LastStatus = ShmReadStatus.BadMagic;
                        return false;
                    }

                    if (local.Version != BridgeSnapshot.ExpectedVersion)
                    {
                        LastStatus = ShmReadStatus.VersionMismatch;
                        return false;
                    }

                    if (!_hasObservedFrame ||
                        local.HostPid != _trackedHostPid ||
                        local.Seq != _lastSeenSeq ||
                        local.FrameCounter != _lastSeenFrameCounter ||
                        local.TimestampMs != _lastSeenTimestampMs)
                    {
                        _hasObservedFrame = true;
                        _trackedHostPid = local.HostPid;
                        _lastSeenSeq = local.Seq;
                        _lastSeenFrameCounter = local.FrameCounter;
                        _lastSeenTimestampMs = local.TimestampMs;
                        _lastProgressLocalTick = nowTick;
                    }

                    var msSinceProgress = Math.Max(0L, nowTick - _lastProgressLocalTick);
                    var freshness = ValidateFrameFreshness(
                        local.HostPid,
                        expectedHostPid,
                        local.TimestampMs,
                        unchecked((ulong)nowTick),
                        msSinceProgress,
                        maxStaleMs,
                        out var frameAgeMs);
                    LastFrameAgeMs = frameAgeMs;

                    if (freshness != ShmReadStatus.Ok)
                    {
                        LastStatus = freshness;
                        shouldCloseMapping = true;
                        _nextOpenAttemptTick = nowTick + RetryOpenIntervalMs;
                        return false;
                    }

                    LastStatus = ShmReadStatus.Ok;
                    snap = local;
                    return true;
                }
            }

            LastStatus = ShmReadStatus.SeqlockContended;
            return false;
        }
        catch (IOException)
        {
            shouldCloseMapping = true;
            ObservedMagic = 0;
            ObservedVersion = 0;
            ObservedHostPid = 0;
            LastFrameAgeMs = -1;
            LastStatus = ShmReadStatus.NotFound;
            return false;
        }
        catch (ObjectDisposedException)
        {
            shouldCloseMapping = true;
            ObservedMagic = 0;
            ObservedVersion = 0;
            ObservedHostPid = 0;
            LastFrameAgeMs = -1;
            LastStatus = ShmReadStatus.NotFound;
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            shouldCloseMapping = true;
            ObservedMagic = 0;
            ObservedVersion = 0;
            ObservedHostPid = 0;
            LastFrameAgeMs = -1;
            LastStatus = ShmReadStatus.AccessDenied;
            return false;
        }
        finally
        {
            if (ptr != null)
            {
                try
                {
                    _accessor?.SafeMemoryMappedViewHandle.ReleasePointer();
                }
                catch
                {
                }
            }

            if (shouldCloseMapping)
            {
                CloseMapping();
                ResetFreshnessTracking();
            }
        }
    }

    private void ResetFreshnessTracking()
    {
        _hasObservedFrame = false;
        _trackedHostPid = 0;
        _lastSeenSeq = 0;
        _lastSeenFrameCounter = 0;
        _lastSeenTimestampMs = 0;
        _lastProgressLocalTick = 0;
    }

    private void TryOpen()
    {
        CloseMapping();
        ResetFreshnessTracking();
        try
        {
            _mmf = MemoryMappedFile.OpenExisting(BridgeSnapshot.MapName, MemoryMappedFileRights.Read);
            _accessor = _mmf.CreateViewAccessor(0, BridgeSnapshot.ExpectedSize, MemoryMappedFileAccess.Read);
        }
        catch (FileNotFoundException)
        {
            CloseMapping();
            ObservedMagic = 0;
            ObservedVersion = 0;
            ObservedHostPid = 0;
            LastFrameAgeMs = -1;
            LastStatus = ShmReadStatus.NotFound;
        }
        catch (IOException)
        {
            CloseMapping();
            ObservedMagic = 0;
            ObservedVersion = 0;
            ObservedHostPid = 0;
            LastFrameAgeMs = -1;
            LastStatus = ShmReadStatus.NotFound;
        }
        catch (UnauthorizedAccessException)
        {
            CloseMapping();
            ObservedMagic = 0;
            ObservedVersion = 0;
            ObservedHostPid = 0;
            LastFrameAgeMs = -1;
            LastStatus = ShmReadStatus.AccessDenied;
        }
    }

    private void CloseMapping()
    {
        _accessor?.Dispose();
        _accessor = null;
        _mmf?.Dispose();
        _mmf = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        CloseMapping();
    }
}
