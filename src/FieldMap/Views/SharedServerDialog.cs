using FieldMap.Core.SharedData;
using Shared;
using Shared.UI;

namespace FieldMap.Views;

/// <summary>Turns the shared data server on or off and says which one (Map data window).</summary>
public sealed class SharedServerDialog : Form
{
    private readonly CheckBox _use = new() { Text = "Use files from the shared data server", AutoSize = true };
    private readonly TextBox _url = new() { Width = 440, PlaceholderText = "fieldmap.example.org" };
    private readonly TextBox _code = new() { Width = 440, UseSystemPasswordChar = true };

    public SharedServerDialog()
    {
        Text = "Shared data server";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(500, 400);
        Padding = new Padding(14);
        var s = AppServices.Settings;
        _use.Checked = s.UseSharedServer;
        _url.Text = s.SharedServerUrl;
        _code.Text = s.SharedServerCode;
        var stack = Ui.Stack(new Padding(0));
        stack.Controls.Add(_use);
        stack.Controls.Add(Ui.Text("AED lists, cell coverage, repeaters and event files uploaded to your Field Map web server (its Manage page) are downloaded here: at start-up, every six hours, and with Get updates now. What you imported on this PC yourself stays.", FontRole.Normal, Brand.Muted));
        void Field(string label, Control c, string? hint = null)
        {
            stack.Controls.Add(Ui.Text(label, FontRole.Bold));
            c.Margin = new Padding(0, 0, 0, 4);
            stack.Controls.Add(c);
            if (hint != null)
                stack.Controls.Add(Ui.Text(hint, FontRole.Normal, Brand.Muted));
        }
        Field("Server address", _url, "The address phones use, e.g. fieldmap.example.org.");
        Field("Access code (if the server has one)", _code, "The same code phones sign in with.");
        foreach (var c in new Control[] { _url, _code, _use })
            c.Styled(FontRole.Large);
        var ok = Ui.Button("Save", ButtonStyle.Primary, Accept);
        var cancel = Ui.Button("Cancel", ButtonStyle.Secondary, () => DialogResult = DialogResult.Cancel);
        var buttons = Ui.ButtonRow(ok, cancel);
        buttons.Dock = DockStyle.Bottom;
        buttons.Height = Ui.TargetHeight + 8;
        Controls.Add(stack);
        Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;
        UiMode.TrackDialog(this);
    }

    private void Accept()
    {
        var url = _url.Text.Trim();
        if (_use.Checked)
        {
            try
            {
                url = SharedLibraryClient.NormalizeServer(url).ToString().TrimEnd('/');
            }
            catch (ArgumentException)
            {
                MessageBox.Show(this, "Enter the server's address, e.g. fieldmap.example.org.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }
        var s = AppServices.Settings;
        s.UseSharedServer = _use.Checked && url.Length > 0;
        s.SharedServerUrl = url;
        s.SharedServerCode = _code.Text.Trim();
        s.Save();
        if (s.UseSharedServer)
            AppServices.SharedFiles?.CheckSoon();
        DialogResult = DialogResult.OK;
    }
}
