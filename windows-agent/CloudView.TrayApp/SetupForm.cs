using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CloudView.Security;

namespace CloudView.TrayApp;

public sealed class SetupForm : Form
{
    private readonly DeviceIdentity _identity;
    private readonly HostConfiguration? _existing;
    private readonly bool _isConfigured;
    private readonly TextBox _backendUrlBox;
    private readonly TextBox _userIdBox;
    private readonly TextBox _accountPasswordBox;
    private readonly TextBox _remotePasswordBox;
    private readonly CheckBox _sharingCheck;
    private readonly CheckBox _cursorCheck;
    private readonly Button _saveBtn;
    private readonly Label _statusLabel;

    public SetupForm(DeviceIdentity identity)
    {
        _identity = identity;
        _existing = _identity.Load();
        _isConfigured = _existing != null && !string.IsNullOrWhiteSpace(_existing.DeviceId);

        Text = "CloudView Host Setup (Laptop A)";
        Width = 460;
        Height = _isConfigured ? 470 : 430;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16),
            ColumnCount = 1,
            AutoSize = true,
        };

        if (_isConfigured)
        {
            var deviceBanner = new Label
            {
                Text = $"Current Device ID: {_existing!.DeviceId}",
                AutoSize = true,
                Font = new Font(Font, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 102, 170),
                Padding = new Padding(0, 0, 0, 6),
            };
            layout.Controls.Add(deviceBanner);
        }

        layout.Controls.Add(new Label { Text = "Backend URL", AutoSize = true });
        _backendUrlBox = new TextBox { Width = 400, Text = _existing?.BackendHttpUrl ?? "http://127.0.0.1:8000" };
        layout.Controls.Add(_backendUrlBox);

        layout.Controls.Add(new Label
        {
            Text = _isConfigured ? "User ID (Email) — leave blank to keep current password" : "User ID (Email)",
            AutoSize = true
        });
        _userIdBox = new TextBox { Width = 400, PlaceholderText = "you@example.com" };
        layout.Controls.Add(_userIdBox);

        layout.Controls.Add(new Label
        {
            Text = _isConfigured
                ? "Account Password — only needed to change password"
                : "Account Password (min 8 chars; auto-creates account if new)",
            AutoSize = true
        });
        _accountPasswordBox = new TextBox { Width = 400, UseSystemPasswordChar = true };
        layout.Controls.Add(_accountPasswordBox);

        layout.Controls.Add(new Label
        {
            Text = _isConfigured
                ? "New Remote Access Password — leave blank to keep current"
                : "Remote Access Password (for Chrome viewer, min 6 chars)",
            AutoSize = true
        });
        _remotePasswordBox = new TextBox { Width = 400, UseSystemPasswordChar = true };
        layout.Controls.Add(_remotePasswordBox);

        _sharingCheck = new CheckBox { Text = "Enable Screen Sharing", Checked = _existing?.ScreenSharingEnabled ?? true, AutoSize = true };
        _cursorCheck = new CheckBox { Text = "Allow Remote Cursor Movement (Movement Only)", Checked = _existing?.CursorPermissionEnabled ?? true, AutoSize = true };
        layout.Controls.Add(_sharingCheck);
        layout.Controls.Add(_cursorCheck);

        _saveBtn = new Button { Text = _isConfigured ? "Connect" : "Register & Connect", Width = 170, Height = 34 };
        _saveBtn.Click += OnSaveClick;
        layout.Controls.Add(_saveBtn);

        _statusLabel = new Label { AutoSize = true, MaximumSize = new Size(400, 0), ForeColor = Color.DarkRed };
        layout.Controls.Add(_statusLabel);

        Controls.Add(layout);
    }

    private async void OnSaveClick(object? sender, EventArgs e)
    {
        var httpUrl = _backendUrlBox.Text.Trim().TrimEnd('/');
        var email = _userIdBox.Text.Trim();
        var accountPassword = _accountPasswordBox.Text;
        var remotePassword = _remotePasswordBox.Text;

        if (!Uri.TryCreate(httpUrl, UriKind.Absolute, out var uri))
        {
            _statusLabel.Text = "Please enter a valid Backend URL.";
            return;
        }

        // Existing device: allow clicking Connect directly without re-entering passwords.
        bool wantsPasswordChange = !string.IsNullOrWhiteSpace(remotePassword)
            || !string.IsNullOrWhiteSpace(email)
            || !string.IsNullOrWhiteSpace(accountPassword);

        if (_isConfigured && !wantsPasswordChange)
        {
            var wsScheme = uri.Scheme == "https" ? "wss" : "ws";
            var updated = new HostConfiguration
            {
                BackendHttpUrl = httpUrl,
                BackendWsUrl = $"{wsScheme}://{uri.Authority}",
                DeviceId = _existing!.DeviceId,
                EncryptedDeviceSecretBase64 = _existing.EncryptedDeviceSecretBase64,
                ScreenSharingEnabled = _sharingCheck.Checked,
                CursorPermissionEnabled = _cursorCheck.Checked,
            };
            _identity.Save(updated);
            DialogResult = DialogResult.OK;
            Close();
            return;
        }

        if (string.IsNullOrWhiteSpace(email))
        {
            _statusLabel.Text = "Please enter your User ID (Email).";
            return;
        }
        if (accountPassword.Length < 8)
        {
            _statusLabel.Text = "Account Password must be at least 8 characters.";
            return;
        }
        if (remotePassword.Length < 6)
        {
            _statusLabel.Text = "Remote Access Password must be at least 6 characters.";
            return;
        }

        _saveBtn.Enabled = false;
        _statusLabel.ForeColor = Color.DimGray;
        _statusLabel.Text = _isConfigured
            ? "Updating remote access password..."
            : "Signing in and registering Laptop A...";

        try
        {
            using var http = new HttpClient();
            var wsScheme = uri.Scheme == "https" ? "wss" : "ws";

            if (_isConfigured)
            {
                var accessToken = await LoginOrRegisterAsync(http, httpUrl, email, accountPassword);
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                var pwResp = await http.PatchAsJsonAsync(
                    $"{httpUrl}/api/v1/devices/{Uri.EscapeDataString(_existing!.DeviceId)}/password",
                    new { new_access_password = remotePassword }
                );

                if (!pwResp.IsSuccessStatusCode)
                {
                    var err = await pwResp.Content.ReadAsStringAsync();
                    throw new InvalidOperationException($"Password update failed: {err}");
                }

                var updated = new HostConfiguration
                {
                    BackendHttpUrl = httpUrl,
                    BackendWsUrl = $"{wsScheme}://{uri.Authority}",
                    DeviceId = _existing.DeviceId,
                    EncryptedDeviceSecretBase64 = _existing.EncryptedDeviceSecretBase64,
                    ScreenSharingEnabled = _sharingCheck.Checked,
                    CursorPermissionEnabled = _cursorCheck.Checked,
                };
                _identity.Save(updated);

                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            var token = await LoginOrRegisterAsync(http, httpUrl, email, accountPassword);
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var regResp = await http.PostAsJsonAsync(
                $"{httpUrl}/api/v1/devices/register",
                new
                {
                    name = Environment.MachineName,
                    os_info = Environment.OSVersion.VersionString,
                    access_password = remotePassword,
                    screen_sharing_enabled = _sharingCheck.Checked,
                    cursor_permission_enabled = _cursorCheck.Checked,
                }
            );

            if (!regResp.IsSuccessStatusCode)
            {
                var err = await regResp.Content.ReadAsStringAsync();
                throw new InvalidOperationException($"Device registration failed: {err}");
            }

            using var regDoc = await regResp.Content.ReadFromJsonAsync<JsonDocument>();
            var deviceId = regDoc!.RootElement.GetProperty("device").GetProperty("device_id").GetString()!;
            var deviceSecret = regDoc.RootElement.GetProperty("device_secret").GetString()!;

            var config = new HostConfiguration
            {
                BackendHttpUrl = httpUrl,
                BackendWsUrl = $"{wsScheme}://{uri.Authority}",
                DeviceId = deviceId,
                ScreenSharingEnabled = _sharingCheck.Checked,
                CursorPermissionEnabled = _cursorCheck.Checked,
            };

            _identity.Save(config, deviceSecret);

            MessageBox.Show(
                $"Laptop A is registered!\n\nDevice ID: {deviceId}\n\nEnter this Device ID in Chrome on Laptop B along with your Remote Access Password.",
                "CloudView Setup Complete",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information
            );

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            _statusLabel.ForeColor = Color.DarkRed;
            _statusLabel.Text = ex.Message;
        }
        finally
        {
            _saveBtn.Enabled = true;
        }
    }

    private static async Task<string> LoginOrRegisterAsync(
        HttpClient http,
        string httpUrl,
        string email,
        string password
    )
    {
        var loginResp = await http.PostAsJsonAsync(
            $"{httpUrl}/api/v1/auth/login",
            new { email, password }
        );

        if (loginResp.IsSuccessStatusCode)
        {
            using var doc = await loginResp.Content.ReadFromJsonAsync<JsonDocument>();
            return doc!.RootElement.GetProperty("access_token").GetString()!;
        }

        if (loginResp.StatusCode == HttpStatusCode.Unauthorized)
        {
            var regResp = await http.PostAsJsonAsync(
                $"{httpUrl}/api/v1/auth/register",
                new { email, password, full_name = Environment.UserName }
            );

            if (regResp.IsSuccessStatusCode)
            {
                using var doc = await regResp.Content.ReadFromJsonAsync<JsonDocument>();
                return doc!.RootElement.GetProperty("access_token").GetString()!;
            }

            if (regResp.StatusCode == HttpStatusCode.Conflict)
            {
                throw new InvalidOperationException("Incorrect Account Password for this User ID.");
            }
        }

        throw new InvalidOperationException($"Authentication failed ({(int)loginResp.StatusCode}).");
    }
}
