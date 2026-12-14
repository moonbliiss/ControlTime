namespace ControlTime;

internal sealed class PasswordForm : ModalDialog
{
    private readonly TextBox password = PasswordInput();

    public PasswordForm(string title, string action = "Подтвердить", bool setup = false, string? description = null)
        : base(title, action, description)
    {
        AddField(Ui.Label(setup ? $"Новый пароль ControlTime (от {ParentPassword.MinimumLength} символов)" : "Пароль ControlTime"), 4);
        AddField(PasswordField(password));
        if (setup)
        {
            var confirmation = PasswordInput();
            AddField(Ui.Label("Повторите пароль"), 4);
            AddField(PasswordField(confirmation));
            ValidateInput = () => ParentPassword.ValidLength(password.Text) && password.Text == confirmation.Text
                ? null : $"Введите одинаковый пароль длиной от {ParentPassword.MinimumLength} до {ParentPassword.MaximumLength} символов.";
        }
        else
            ValidateInput = () => password.TextLength == 0 ? "Введите пароль ControlTime." : null;

        Shown += (_, _) => password.Focus();
    }

    public string TakePassword()
    {
        string value = password.Text;
        password.Clear();
        return value;
    }

    internal static TextBox PasswordInput() => new()
    {
        UseSystemPasswordChar = true, MaxLength = ParentPassword.MaximumLength, BorderStyle = BorderStyle.None,
        BackColor = Ui.Canvas, ForeColor = Ui.Ink, AccessibleName = "Пароль ControlTime",
        Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(10, 0, 0, 0)
    };

    internal static Control PasswordField(TextBox input)
    {
        var field = new Surface(Ui.Canvas, Ui.Line, 8)
        {
            Height = 36, Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(1)
        };
        var layout = Ui.SingleRow();
        layout.ColumnCount = 2;
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 36));
        var eye = Ui.IconButton("Показать пароль", Glyph.Eye);
        eye.Margin = Padding.Empty;
        eye.Click += (_, _) =>
        {
            input.UseSystemPasswordChar = !input.UseSystemPasswordChar;
            eye.Symbol = input.UseSystemPasswordChar ? Glyph.Eye : Glyph.Hide;
            eye.AccessibleName = input.UseSystemPasswordChar ? "Показать пароль" : "Скрыть пароль";
            eye.Invalidate();
            input.Focus();
            input.SelectionStart = input.TextLength;
        };
        layout.Controls.Add(input, 0, 0);
        layout.Controls.Add(eye, 1, 0);
        field.Controls.Add(layout);
        return field;
    }
}
