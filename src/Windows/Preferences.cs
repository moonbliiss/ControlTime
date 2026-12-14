namespace ControlTime;

internal sealed partial class SettingsPages
{
    private readonly AppUpdates updates;
    private readonly Label timeSource = Ui.Label("", 10, true, Ui.Purple);
    private readonly Label version = Ui.Label("", 9, color: Ui.Muted);
    private readonly UiButton check = Ui.Button("Проверить обновления", width: 225);
    private readonly CheckBox warnings = Preference("Предупреждать со звуком за 15, 5 и 1 минуту");
    private readonly CheckBox autoPause = Preference("Автопауза после 5 минут без мыши и клавиатуры");
    private readonly CheckBox autoUpdate = Preference("Автоматически загружать обновления с GitHub");

    private static CheckBox Preference(string text) => new()
    {
        Text = text, AutoSize = true, Margin = new Padding(0, 4, 0, 0)
    };

    private TableLayoutPanel BuildPreferences()
    {
        var page = Page("Настройки");
        var card = Group();
        var rows = CreateList();
        rows.AddRow(Ui.Label("Время ControlTime", 11, true), 26);
        rows.AddRow(timeSource, 29);
        rows.AddRow(warnings, 32);
        rows.AddRow(autoPause, 32);
        rows.AddRow(autoUpdate, 32);
        card.Controls.Add(rows);
        page.AddRow(card);
        page.AddRow(Ui.Space(12), 12);
        check.Click += async (_, _) =>
        {
            if (updates.CanInstall)
                updates.Install();
            else
            {
                check.Enabled = false;
                await updates.Check();
            }
            if (!IsDisposed) RefreshUpdate();
        };
        var buttons = Ui.Row(Ui.Button("Изменить пароль", ChangePassword, Glyph.Lock), check);
        page.AddRow(buttons, 41);
        page.AddRow(version, 26);
        page.AddRow(Ui.Space(0), -1);
        AddFooter(page, 3);
        return page;
    }

    public void RefreshStatus(Status status)
    {
        timeSource.Text = status.ClockText ?? "Проверка времени…";
        RefreshUpdate();
    }

    private void RefreshUpdate()
    {
        version.Text = updates.Message;
        check.Enabled = !updates.Checking;
        check.Text = updates.CanInstall ? "Установить обновление" : "Проверить обновления";
    }

    private void ChangePassword()
    {
        using var form = new ModalDialog("Изменить пароль", "Изменить");
        TextBox Input(string caption)
        {
            var field = PasswordForm.PasswordInput();
            field.AccessibleName = caption;
            form.AddField(Ui.Label(caption), 4);
            form.AddField(PasswordForm.PasswordField(field));
            return field;
        }
        var previous = Input("Текущий пароль");
        var replacement = Input("Новый пароль (от 4 символов)");
        var confirm = Input("Повторите новый пароль");
        form.Shown += (_, _) => previous.Focus();
        form.ValidateInput = () => previous.TextLength == 0 ? "Введите текущий пароль."
            : !ParentPassword.ValidLength(replacement.Text) ? "Нужно от 4 до 128 символов."
            : confirm.Text != replacement.Text ? "Новые пароли не совпадают." : null;
        form.SubmitAsync = async () =>
        {
            var request = new Request("password", previous.Text, NewPassword: replacement.Text);
            previous.Clear();
            return (await send(request)).Error;
        };
        if (form.ShowOver(owner) == DialogResult.OK)
            SetFeedback(3, "Пароль изменён.");
    }

    private void EditWeek()
    {
        if (SelectedScenario is not { DailyMinutes: int minutes } current) return;
        using var form = new ModalDialog("Лимиты по дням недели", "Применить",
            "Минуты в день. Укажите 0, чтобы закрыть доступ.", 430);
        string[] names = ["Понедельник", "Вторник", "Среда", "Четверг", "Пятница", "Суббота", "Воскресенье"];
        var inputs = new List<NumericUpDown>();
        for (int i = 0; i < names.Length; i++)
        {
            var input = new NumericUpDown
            {
                Maximum = 1440, Value = current.WeekMinutes?[i] ?? minutes,
                AccessibleName = names[i], Width = 96, TextAlign = HorizontalAlignment.Center
            };
            var name = Ui.Label(names[i]);
            name.AutoSize = false;
            name.Size = new Size(175, 27);
            name.TextAlign = ContentAlignment.MiddleLeft;
            var unit = Ui.Label("мин", 10, color: Ui.Muted);
            unit.Margin = new Padding(8, 4, 0, 0);
            form.AddField(Ui.Row(name, input, unit), 4);
            inputs.Add(input);
        }
        if (form.ShowOver(owner) != DialogResult.OK) return;
        scenarios[scenarioPicker.SelectedIndex] = current with { WeekMinutes = inputs.Select(n => (int)n.Value).ToArray() };
        DrawTimeline();
        SetFeedback(0, "Нажмите «Сохранить», чтобы применить лимиты.");
    }
}
