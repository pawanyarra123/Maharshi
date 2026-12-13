using CloudView.Capture;
using CloudView.Security;
using CloudView.Service;
using CloudView.Streaming;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "CloudViewService";
});

builder.Services.AddSingleton<DeviceIdentity>();
builder.Services.AddSingleton<SessionValidator>();
builder.Services.AddSingleton<InputPolicy>();
builder.Services.AddSingleton<MonitorManager>();
builder.Services.AddSingleton<ScreenCapture>();
builder.Services.AddSingleton<FrameProcessor>();
builder.Services.AddSingleton<VideoEncoder>();
builder.Services.AddSingleton<ConnectionManager>();
builder.Services.AddSingleton<WebRtcManager>();
builder.Services.AddSingleton<CloudConnection>();
builder.Services.AddHostedService<AgentWorker>();

var host = builder.Build();
host.Run();
