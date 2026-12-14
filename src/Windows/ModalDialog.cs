using System.ComponentModel;

namespace ControlTime;

internal class ModalDialog : Form
{
    private readonly TableLayoutPanel fields = Ui.Layout(18);
    private readonly Label error = Ui.Label("", 9, color: Ui.Error);
    private readonly UiButton cancel = Ui.Button("Отмена");
    private readonly UiButton apply;
    private readonly int dialogWidth;
    private bool finishedLayout;
    private bool submitting;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool KeepOnBlock { get; init; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<string?>? ValidateInput { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<Task<string?>>? SubmitAsync { get; set; }

    public ModalDialog(string title, string action, string? description = null, int width = 404)
    {
        Text = title;
        Font = Ui.Font();
        BackColor = Ui.Canvas;
        ForeColor = Ui.Ink;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.None;
        dialogWidth = width;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        fields.Dock = DockStyle.Top;
        fields.AutoSize = true;
        fields.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        AddField(Ui.Label(title, 15, true), 8);
        if (description is not null)
            AddField(Ui.Label(description, 9, color: Ui.Muted), 10);
        error.Visible = false;
        error.MaximumSize = new Size(width - 36, 0);

        apply = Ui.Button(action, primary: true);
        apply.Click += async (_, _) => await Submit();
        cancel.DialogResult = DialogResult.Cancel;
        AcceptButton = apply;
        CancelButton = cancel;
        Controls.Add(fields);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ClassStyle |= 0x00020000; // CS_DROPSHADOW
            return parameters;
        }
    }

    public void AddField(Control field, int gap = 8)
    {
        fields.AddRow(field);
        if (gap > 0)
            fields.AddRow(Ui.Space(gap), gap);
    }

    protected override void OnLoad(EventArgs e)
    {
        if (!finishedLayout)
        {
            finishedLayout = true;
            InitializeFooter();
        }
        FitContent();
        base.OnLoad(e);
    }

    private void InitializeFooter()
    {
        AddField(error, 0);
        var actions = Ui.Layout();
        actions.AutoSize = true;
        actions.ColumnCount = 2;
        actions.ColumnStyles.Clear();
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        actions.Padding = new Padding(0, 7, 0, 0);
        cancel.AutoSize = apply.AutoSize = false;
        cancel.Dock = apply.Dock = DockStyle.Fill;
        apply.Margin = Padding.Empty;
        actions.Controls.Add(cancel, 0, 0);
        actions.Controls.Add(apply, 1, 0);
        AddField(actions, 0);
    }

    public DialogResult ShowOver(Form owner)
    {
        using var dimmer = new Dimmer(owner, this);
        dimmer.Show(owner);
        return ShowDialog(dimmer);
    }

    public static bool HandleBlock(Form owner)
    {
        bool hasPrompt = false;
        foreach (var dimmer in owner.OwnedForms.OfType<Dimmer>())
        {
            if (dimmer.Dialog.KeepOnBlock)
            {
                dimmer.TopMost = dimmer.Dialog.TopMost = true;
                dimmer.Dialog.Activate();
                hasPrompt = true;
            }
            else
                dimmer.Dialog.Close();
        }
        return hasPrompt;
    }

    private async Task Submit()
    {
        if (submitting)
            return;

        string? validation = ValidateInput?.Invoke();
        if (validation is not null)
        {
            ShowError(validation);
            return;
        }

        if (SubmitAsync is not null)
        {
            submitting = true;
            string caption = apply.Text;
            apply.Text = "Проверка…";
            UseWaitCursor = true;
            apply.Enabled = cancel.Enabled = false;
            error.Visible = false;
            try
            {
                validation = await SubmitAsync();
            }
            catch (Exception error)
            {
                validation = ServiceChannel.DescribeFailure(error);
            }
            finally
            {
                submitting = false;
                if (!IsDisposed && Visible)
                {
                    apply.Text = caption;
                    UseWaitCursor = false;
                    apply.Enabled = cancel.Enabled = true;
                }
            }
        }

        if (IsDisposed || !Visible)
            return;
        if (validation is not null)
            ShowError(validation);
        else
            DialogResult = DialogResult.OK;
    }

    private void ShowError(string message)
    {
        error.Text = message;
        error.Margin = new Padding(0, 2, 0, 5);
        error.Visible = true;
        FitContent();
    }

    private void FitContent()
    {
        int width = LogicalToDeviceUnits(dialogWidth);
        ClientSize = new Size(width, fields.GetPreferredSize(new Size(width, 0)).Height);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (ClientSize.Width < 2 || ClientSize.Height < 2)
            return;
        using var path = Ui.Rounded(ClientRectangle, LogicalToDeviceUnits(14));
        var previous = Region;
        Region = new Region(path);
        previous?.Dispose();
    }

    private sealed class Dimmer : Form
    {
        private readonly Form main;
        public ModalDialog Dialog { get; }

        public Dimmer(Form main, ModalDialog dialog)
        {
            this.main = main;
            Dialog = dialog;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            BackColor = Ui.Ink;
            Opacity = 0.26;
            TopMost = main.TopMost;
            Fit();
            main.LocationChanged += FitOwner;
            main.ClientSizeChanged += FitOwner;
        }

        protected override bool ShowWithoutActivation => true;
        private void Fit() => Bounds = main.RectangleToScreen(main.ClientRectangle);
        private void FitOwner(object? sender, EventArgs e) => Fit();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                main.LocationChanged -= FitOwner;
                main.ClientSizeChanged -= FitOwner;
            }
            base.Dispose(disposing);
        }
    }
}
