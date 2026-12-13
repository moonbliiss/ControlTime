using System.Diagnostics;

namespace ControlTime;

internal sealed class Dashboard : Form
{
    private readonly Panel shell = new() { Dock = DockStyle.Fill, BackColor = Ui.Canvas };
    private readonly Panel content = new() { Dock = DockStyle.Fill, BackColor = Ui.Canvas, Padding = new Padding(19, 10, 19, 15) };
    private readonly UiButton[] navigation;
    private readonly TodayPage today;
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 500 };
    private readonly SemaphoreSlim channel = new(1, 1);
    private readonly NotifyIcon tray;
    private readonly ContextMenuStrip trayMenu = new();
    private Status status = new(false, false, false, "Подключение к службе ControlTime…");
    private SettingsPages? settingsPages;
    private int currentPage;
    private bool blocked;

    public Dashboard(bool startHidden, EventWaitHandle showWindow)
    {
        Text = "ControlTime";
        Icon = Ui.AppIcon;
        Font = Ui.Font();
        ForeColor = Ui.Ink;
        BackColor = Ui.Rail;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(790, 398);
        MinimumSize = new Size(773, 425);

        navigation =
        [
            Nav("Сегодня", Glyph.Home, 0), Nav("Сценарии", Glyph.Calendar, 1),
            Nav("Запретные часы", Glyph.Clock, 2), Nav("Выключение", Glyph.Power, 3)
        ];
        var rail = new Panel { Dock = DockStyle.Left, Width = 187, BackColor = Ui.Rail, Padding = new Padding(11, 15, 11, 0) };
        var links = Ui.Layout();
        foreach (var button in navigation)
            links.AddRow(button, 42);
        var divider = new Panel { BackColor = Ui.Line, Dock = DockStyle.Fill, Margin = new Padding(5, 0, 5, 0) };
        links.AddRow(Ui.Space(10), 10);
        links.AddRow(divider, 1);
        links.AddRow(Ui.Space(0), -1);
        rail.Controls.Add(links);

        today = new TodayPage(EnterParentMode, EnterChildMode, InitializePassword,
            async password => (await Send(new Request("parent", password))).Error);
        content.Controls.Add(today);
        shell.Controls.Add(content);
        shell.Controls.Add(rail);
        Controls.Add(shell);
        SelectPage(0);
        today.Apply(status, connected: false);
        UpdateNavigation();

        trayMenu.Items.Add("Открыть ControlTime", null, (_, _) => Reveal());
        tray = new NotifyIcon { Text = "ControlTime", Icon = Ui.AppIcon, Visible = true, ContextMenuStrip = trayMenu };
        tray.DoubleClick += (_, _) => Reveal();
        Shown += async (_, _) =>
        {
            if (startHidden && !blocked)
                Hide();
            refresh.Start();
            await Poll();
        };
        refresh.Tick += async (_, _) =>
        {
            if (showWindow.WaitOne(0))
                Reveal();
            await Poll();
        };
        ClientSizeChanged += (_, _) => PositionShell();
        FormClosing += (_, args) =>
        {
            if (args.CloseReason != CloseReason.UserClosing)
                return;
            args.Cancel = true;
            if (!blocked)
                Hide();
        };
    }

    private UiButton Nav(string text, Glyph icon, int page)
    {
        var button = Ui.Button(text, () => SelectPage(page), icon, width: 165);
        button.AlignLeft = true;
        button.Dock = DockStyle.Fill;
        button.Margin = new Padding(0, 0, 0, 5);
        return button;
    }

    private void SelectPage(int page)
    {
        if (page > 0 && (blocked || status.Settings is null))
            return;

        if (page > 0 && settingsPages is null && status.Settings is { } settings)
        {
            settingsPages = new SettingsPages(this, settings, Send);
            content.Controls.Add(settingsPages);
        }

        currentPage = page;
        for (int i = 0; i < navigation.Length; i++)
            navigation[i].Selected = i == page;
        today.Visible = page == 0;
        if (settingsPages is not null)
        {
            settingsPages.Visible = page != 0;
            if (page > 0)
                settingsPages.ShowPage(page - 1);
        }
    }

    private async Task Poll()
    {
        if (!channel.Wait(0))
            return;

        try
        {
            var value = await ServiceChannel.Send(new Request("dashboard"));
            if (value.Error is null)
                Apply(value);
            else
                ShowDisconnected(value.Error);
        }
        catch (Exception)
        {
            ShowDisconnected("Служба ControlTime недоступна. Проверяем подключение…");
        }
        finally
        {
            channel.Release();
        }
    }

    private void ShowDisconnected(string message) =>
        today.Apply(status with { Message = message, Timer = null }, connected: false);

    private async Task<Status> Send(Request request)
    {
        await channel.WaitAsync();
        try
        {
            var response = await ServiceChannel.Send(request);
            if (response.Error is null)
            {
                Apply(response);
                today.ShowFeedback("");
            }
            return response;
        }
        finally
        {
            channel.Release();
        }
    }

    private void EnterParentMode()
    {
        if (!status.Configured || status.ParentMode)
            return;
        using var prompt = new PasswordForm("Родительский режим", "Войти") { KeepOnBlock = true };
        prompt.SubmitAsync = async () => (await Send(new Request("parent", prompt.TakePassword()))).Error;
        prompt.ShowOver(this);
    }

    private async void EnterChildMode()
    {
        if (!status.ParentMode)
            return;
        try
        {
            var response = await Send(new Request("child"));
            today.ShowFeedback(response.Error ?? "");
        }
        catch (Exception)
        {
            today.ShowFeedback("Служба ControlTime не ответила. Повторите попытку.");
        }
    }

    private void InitializePassword()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--setup")
            {
                UseShellExecute = true, Verb = "runas"
            });
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            today.ShowFeedback(error.Message);
        }
    }

    private void Apply(Status value)
    {
        status = value;
        today.Apply(value, connected: true);
        if (blocked != value.Blocked)
        {
            blocked = value.Blocked;
            if (blocked)
            {
                SelectPage(0);
                FormBorderStyle = FormBorderStyle.None;
                TopMost = true;
                WindowState = FormWindowState.Maximized;
                PositionShell();
                bool promptOpen = ModalDialog.HandleBlock(this);
                Reveal();
                if (!promptOpen)
                    today.FocusPassword();
            }
            else
            {
                TopMost = false;
                FormBorderStyle = FormBorderStyle.Sizable;
                WindowState = FormWindowState.Normal;
                PositionShell();
            }
        }
        if (currentPage > 0 && value.Settings is null)
            SelectPage(0);
        UpdateNavigation();
    }

    private void PositionShell()
    {
        if (!blocked)
        {
            shell.Dock = DockStyle.Fill;
            return;
        }
        shell.Dock = DockStyle.None;
        int width = Math.Min(ClientSize.Width, LogicalToDeviceUnits(790));
        int height = Math.Min(ClientSize.Height, LogicalToDeviceUnits(398));
        shell.Bounds = new Rectangle((ClientSize.Width - width) / 2, (ClientSize.Height - height) / 2, width, height);
    }

    private void UpdateNavigation()
    {
        for (int i = 1; i < navigation.Length; i++)
            navigation[i].Enabled = !blocked && status.Settings is not null;
    }

    private void Reveal()
    {
        Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = blocked ? FormWindowState.Maximized : FormWindowState.Normal;
        Activate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            refresh.Dispose();
            tray.Dispose();
            trayMenu.Dispose();
        }
        base.Dispose(disposing);
    }
}
