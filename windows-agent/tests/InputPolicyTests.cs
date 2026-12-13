using CloudView.Security;
using Xunit;

namespace CloudView.Tests;

public sealed class InputPolicyTests
{
    private static readonly IReadOnlyDictionary<string, MonitorBounds> Monitors =
        new Dictionary<string, MonitorBounds>
        {
            ["PRIMARY"] = new("PRIMARY", 0, 0, 1920, 1080),
        };

    [Fact]
    public void Allows_CursorMove_When_Session_And_Cursor_Are_Authorized()
    {
        var validator = new SessionValidator();
        validator.TryStartSession("sess-1", cursorEnabled: true);

        int movedX = -1, movedY = -1;
        var policy = new InputPolicy(validator, (x, y) =>
        {
            movedX = x;
            movedY = y;
            return true;
        });

        bool ok = policy.TryProcessInputMessage(
            "sess-1",
            """{"type":"cursor_move","x":0.5,"y":0.5,"monitor_id":"PRIMARY"}""",
            Monitors,
            out var reason
        );

        Assert.True(ok, reason);
        Assert.Equal(960, movedX);
        Assert.Equal(540, movedY);
    }

    [Theory]
    [InlineData("""{"type":"mouse_click","button":"left"}""")]
    [InlineData("""{"type":"key_down","key":"Enter"}""")]
    [InlineData("""{"type":"wheel","deltaY":120}""")]
    [InlineData("""{"type":"clipboard_paste","text":"secret"}""")]
    public void Rejects_All_NonMovement_Operations(string payload)
    {
        var validator = new SessionValidator();
        validator.TryStartSession("sess-1", cursorEnabled: true);

        var policy = new InputPolicy(validator, (_, _) => true);
        bool ok = policy.TryProcessInputMessage("sess-1", payload, Monitors, out var reason);

        Assert.False(ok);
        Assert.Contains("blocked", reason, StringComparison.OrdinalIgnoreCase);
    }
}
