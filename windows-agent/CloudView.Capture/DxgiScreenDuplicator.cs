using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace CloudView.Capture;

/// <summary>
/// Captures the full GPU-composited desktop output via DXGI Desktop Duplication,
/// ensuring hardware-accelerated apps (Edge, Chrome, VS Code, Electron, games) are visible.
/// </summary>
internal sealed class DxgiScreenDuplicator : IDisposable
{
    private readonly object _sync = new();
    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private IDXGIOutputDuplication? _duplication;
    private ID3D11Texture2D? _stagingTexture;
    private string? _activeOutputName;
    private int _width;
    private int _height;
    private byte[]? _lastFrameBuffer;

    public CapturedFrame? TryCapture(string? targetDeviceName)
    {
        lock (_sync)
        {
            if (!EnsureInitialized(targetDeviceName))
            {
                return null;
            }

            try
            {
                var res = _duplication!.AcquireNextFrame(16, out _, out var desktopResource);
                if (res == Vortice.DXGI.ResultCode.WaitTimeout)
                {
                    if (_lastFrameBuffer != null)
                    {
                        return new CapturedFrame(_lastFrameBuffer, _width, _height, Environment.TickCount64);
                    }
                    return null;
                }

                if (res == Vortice.DXGI.ResultCode.AccessLost)
                {
                    Reset();
                    return null;
                }

                if (res.Failure || desktopResource == null)
                {
                    return _lastFrameBuffer != null
                        ? new CapturedFrame(_lastFrameBuffer, _width, _height, Environment.TickCount64)
                        : null;
                }

                try
                {
                    using var gpuTex = desktopResource.QueryInterface<ID3D11Texture2D>();
                    _context!.CopyResource(_stagingTexture!, gpuTex);

                    var mapped = _context.Map(_stagingTexture!, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
                    try
                    {
                        int stride = _width * 4;
                        var buffer = new byte[stride * _height];
                        for (int y = 0; y < _height; y++)
                        {
                            Marshal.Copy(
                                IntPtr.Add(mapped.DataPointer, y * (int)mapped.RowPitch),
                                buffer,
                                y * stride,
                                stride
                            );
                        }
                        _lastFrameBuffer = buffer;
                        return new CapturedFrame(buffer, _width, _height, Environment.TickCount64);
                    }
                    finally
                    {
                        _context.Unmap(_stagingTexture!, 0);
                    }
                }
                finally
                {
                    desktopResource.Dispose();
                    _duplication.ReleaseFrame();
                }
            }
            catch
            {
                Reset();
                return null;
            }
        }
    }

    private bool EnsureInitialized(string? targetDeviceName)
    {
        if (_duplication != null && string.Equals(_activeOutputName, targetDeviceName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        Reset();

        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
            {
                using (adapter)
                {
                    for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
                    {
                        using (output)
                        {
                            var desc = output.Description;
                            if (!string.IsNullOrEmpty(targetDeviceName)
                                && !string.Equals(desc.DeviceName, targetDeviceName, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            if (D3D11.D3D11CreateDevice(
                                    adapter,
                                    DriverType.Unknown,
                                    DeviceCreationFlags.BgraSupport,
                                    new[] { FeatureLevel.Level_11_0, FeatureLevel.Level_10_0 },
                                    out _device).Failure || _device == null)
                            {
                                continue;
                            }

                            _context = _device.ImmediateContext;
                            using var output1 = output.QueryInterface<IDXGIOutput1>();
                            _duplication = output1.DuplicateOutput(_device);

                            _width = desc.DesktopCoordinates.Right - desc.DesktopCoordinates.Left;
                            _height = desc.DesktopCoordinates.Bottom - desc.DesktopCoordinates.Top;
                            _activeOutputName = desc.DeviceName;

                            _stagingTexture = _device.CreateTexture2D(new Texture2DDescription
                            {
                                Width = (uint)_width,
                                Height = (uint)_height,
                                MipLevels = 1,
                                ArraySize = 1,
                                Format = Format.B8G8R8A8_UNorm,
                                SampleDescription = new SampleDescription(1, 0),
                                Usage = ResourceUsage.Staging,
                                BindFlags = BindFlags.None,
                                CPUAccessFlags = CpuAccessFlags.Read,
                                MiscFlags = ResourceOptionFlags.None,
                            });

                            return true;
                        }
                    }
                }
            }
        }
        catch
        {
            Reset();
        }

        return false;
    }

    private void Reset()
    {
        _lastFrameBuffer = null;
        _stagingTexture?.Dispose();
        _stagingTexture = null;
        _duplication?.Dispose();
        _duplication = null;
        _context?.Dispose();
        _context = null;
        _device?.Dispose();
        _device = null;
        _activeOutputName = null;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            Reset();
        }
    }
}
