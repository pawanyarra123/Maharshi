using CloudView.Security;
using Xunit;

namespace CloudView.Tests;

public sealed class SessionValidatorTests
{
    [Fact]
    public void Disabling_Sharing_Terminates_Active_Session_And_Blocks_Cursor()
    {
        var validator = new SessionValidator();
        Assert.True(validator.TryStartSession("sess-abc", cursorEnabled: true));
        Assert.True(validator.CanMoveCursor("sess-abc"));

        validator.SetSharingEnabled(false);

        Assert.Null(validator.ActiveSessionId);
        Assert.False(validator.CanMoveCursor("sess-abc"));
        Assert.False(validator.TryStartSession("sess-def", cursorEnabled: true));
    }
}
