namespace ControlTime;

internal sealed partial class SettingsPages : UserControl
{
    private static readonly DayOfWeek[] Days = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
        DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];
    private static readonly string[] ShortDays = ["Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс"];
    private readonly Form owner;
    private readonly Func<Request, Task<Status>> send;
    private readonly List<Scenario> scenarios;
    private readonly List<QuietHours> quietHours;
    private Guid activeScenario;
    private Settings savedSettings;
    private readonly RadioButton scheduled = new() { Text = "Занятия и перерывы", AutoSize = true };
    private readonly RadioButton daily = new() { Text = "Дневной лимит", AutoSize = true };
    private readonly UiButton addStage;
    private readonly UiButton addBreak;
    private int selectedSession = -1;
    private int? draggedSession;
    private DayOfWeek? dayFilter;
    private readonly ComboBox scenarioPicker = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly UiButton active = Ui.Button("", width: 145);
    private readonly TableLayoutPanel timeline = CreateList();
    private readonly TableLayoutPanel intervals = CreateList();
    private readonly FlowLayoutPanel days = Ui.Row();
    private readonly ToolTip hints = new();
    private readonly Label timelineNote = Ui.Label("", 9, color: Ui.Muted);
    private readonly Label[] feedback = [Ui.Label("", 9), Ui.Label("", 9), Ui.Label("", 9), Ui.Label("", 9)];
    private readonly Control[] pages;
    private readonly ComboBox timeZone = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly RadioButton powerOff = new() { Text = "Выключить ПК", AutoSize = true, Margin = Padding.Empty };
    private readonly RadioButton logOff = new() { Text = "Завершить сеанс", AutoSize = true, Margin = new Padding(0, 3, 0, 0) };
    private readonly ToggleSwitch dailyShutdown = new() { AccessibleName = "Ежедневное выключение", Margin = Padding.Empty };
    private readonly DateTimePicker shutdownTime;
    private readonly NumericUpDown passwordSeconds = new()
    {
        Minimum = Settings.MinPasswordSeconds, Maximum = Settings.MaxPasswordSeconds,
        AccessibleName = "Время на ввод пароля в секундах", Width = 90, Margin = new Padding(0, 5, 0, 0)
    };

    public SettingsPages(Form owner, Settings settings, Func<Request, Task<Status>> send, AppUpdates updates)
    {
        this.owner = owner;
        this.updates = updates;
        autoPause.Checked = settings.AutoPause;
        warnings.Checked = settings.Warnings;
        autoUpdate.Checked = settings.AutoUpdate;
        this.send = send;
        scenarios = settings.GetScenarios().ToList();
        quietHours = settings.QuietHours.ToList();
        savedSettings = settings;
        activeScenario = settings.GetActiveScenarioId();
        addStage = Ui.Button("Занятие", AddSession, Glyph.Add);
        addBreak = Ui.Button("Перерыв", AddBreak, Glyph.Add);
        passwordSeconds.Value = settings.PasswordSeconds;
        shutdownTime = Ui.TimeInput(settings.DailyShutdownMinute ?? 22 * 60);
        shutdownTime.Enabled = dailyShutdown.Checked = settings.DailyShutdownMinute is not null;
        var zones = TimeZoneInfo.GetSystemTimeZones().ToList();
        var configuredZone = zones.FirstOrDefault(zone => zone.Id.Equals(settings.TimeZoneId, StringComparison.OrdinalIgnoreCase));
        if (configuredZone is null)
        {
            configuredZone = settings.GetTimeZone();
            zones.Add(configuredZone);
        }
        timeZone.Items.AddRange(zones.Cast<object>().ToArray());
        timeZone.SelectedItem = configuredZone;
        powerOff.Checked = settings.ShutDownOnLimit;
        logOff.Checked = !powerOff.Checked;

        Dock = DockStyle.Fill;
        pages = [BuildScenarios(), BuildQuietHours(), BuildShutdown(), BuildPreferences()];
        Controls.AddRange(pages);
        ReloadScenarios(scenarios.FindIndex(s => s.Id == activeScenario));
        DrawIntervals();
    }

    public void ShowPage(int index)
    {
        for (int i = 0; i < pages.Length; i++)
            pages[i].Visible = i == index;
    }

    private TableLayoutPanel BuildScenarios()
    {
        var page = Page("Сценарии");
        var toolbar = Ui.SingleRow();
        toolbar.ColumnCount = 4;
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        scenarioPicker.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        scenarioPicker.Margin = new Padding(0, 0, 8, 0);
        scenarioPicker.AccessibleName = "Сценарий";
        active.Positive = true;
        scenarioPicker.SelectedIndexChanged += (_, _) =>
        {
            selectedSession = (SelectedScenario?.Sessions.Length ?? 0) - 1;
            DrawTimeline();
        };
        active.Click += (_, _) =>
        {
            if (SelectedScenario is { } scenario)
                activeScenario = scenario.Id;
            DrawTimeline();
        };
        toolbar.Controls.Add(scenarioPicker, 0, 0);
        toolbar.Controls.Add(active, 1, 0);
        toolbar.Controls.Add(Ui.Button("Новый сценарий", () => NameScenario(true), Glyph.Add), 2, 0);

        var more = Ui.IconButton("Действия со сценарием", Glyph.More);
        more.Margin = Padding.Empty;
        var menu = new ContextMenuStrip();
        menu.Items.Add("Переименовать сценарий", null, (_, _) => NameScenario(false));
        menu.Items.Add("Удалить сценарий", null, (_, _) => RemoveScenario());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Сохранить и начать заново сегодня", null, (_, _) => Save(0, reset: true));
        more.ContextMenuStrip = menu;
        more.Disposed += (_, _) => menu.Dispose();
        more.Click += (_, _) => menu.Show(more, new Point(0, more.Height));
        toolbar.Controls.Add(more, 3, 0);
        page.AddRow(toolbar, 39);
        scheduled.CheckedChanged += (_, _) => SelectMode(scheduled, false);
        daily.CheckedChanged += (_, _) => SelectMode(daily, true);
        page.AddRow(Ui.Row(scheduled, daily), 34);
        page.AddRow(ListCard(timeline), -1);
        page.AddRow(timelineNote);
        AddFooter(page, 0, addStage, addBreak);
        return page;
    }

    private TableLayoutPanel BuildQuietHours()
    {
        var page = Page("Запретные часы");
        page.AddRow(days, 41);
        page.AddRow(ListCard(intervals, Ui.Canvas, bordered: false), -1);
        AddFooter(page, 1, Ui.Button("Добавить интервал", () => EditInterval(null, null), Glyph.Add));
        return page;
    }

    private TableLayoutPanel BuildShutdown()
    {
        var page = Page("Выключение");
        var behavior = Group();
        var behaviorContent = CreateList();
        var options = Ui.SingleRow();
        options.AutoSize = true;
        options.ColumnCount = 2;
        options.ColumnStyles.Clear();
        options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        var action = CreateList();
        action.AddRow(Ui.Label("Когда доступ закрывается", 11, true));
        action.AddRow(powerOff);
        action.AddRow(logOff);
        var grace = CreateList();
        grace.AddRow(Ui.Label("На ввод пароля, с", 11, true));
        grace.AddRow(passwordSeconds);
        options.Controls.Add(action, 0, 0);
        options.Controls.Add(grace, 1, 0);
        behaviorContent.AddRow(options);
        behavior.Controls.Add(behaviorContent);
        page.AddRow(behavior);
        page.AddRow(Ui.Space(9), 9);

        var daily = Group();
        var dailyContent = CreateList();
        var header = Ui.SingleRow();
        header.ColumnCount = 2;
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var title = Ui.Label("Ежедневное выключение", 11, true);
        title.Anchor = AnchorStyles.Left;
        header.Controls.Add(title, 0, 0);
        header.Controls.Add(dailyShutdown, 1, 0);
        dailyContent.AddRow(header, 30);
        var note = Ui.Label("Только в детском режиме", 9, color: Ui.Muted);
        note.Margin = new Padding(8, 7, 0, 0);
        shutdownTime.AccessibleName = "Время ежедневного выключения";
        dailyContent.AddRow(Ui.Row(shutdownTime, note));
        daily.Controls.Add(dailyContent);
        dailyShutdown.CheckedChanged += (_, _) => shutdownTime.Enabled = dailyShutdown.Checked;
        page.AddRow(daily);
        page.AddRow(Ui.Space(9), 9);

        var zone = Group();
        var zoneContent = CreateList();
        zoneContent.AddRow(Ui.Label("Часовой пояс", 10, true));
        timeZone.AccessibleName = "Часовой пояс";
        timeZone.Margin = new Padding(0, 4, 0, 0);
        zoneContent.AddRow(timeZone);
        zone.Controls.Add(zoneContent);
        page.AddRow(zone);
        page.AddRow(Ui.Space(0), -1);
        AddFooter(page, 2);
        return page;
    }

    private static TableLayoutPanel Page(string title)
    {
        var page = Ui.Layout();
        var heading = Ui.Heading(title);
        heading.Anchor = AnchorStyles.Left;
        page.AddRow(heading, 47);
        return page;
    }

    private void AddFooter(TableLayoutPanel page, int index, params Control[] tools)
    {
        feedback[index].Visible = false;
        page.AddRow(feedback[index]);
        var footer = Ui.SingleRow();
        if (tools.Length > 0)
        {
            footer.ColumnCount = 2;
            footer.ColumnStyles.Clear();
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
            if (tools.Length == 1)
            {
                tools[0].Dock = DockStyle.Fill;
                footer.Controls.Add(tools[0], 0, 0);
            }
            else
                footer.Controls.Add(Ui.Row(tools), 0, 0);
        }

        var save = Ui.Button("Сохранить", primary: true);
        save.Dock = DockStyle.Fill;
        save.Margin = Padding.Empty;
        save.Click += (_, _) => Save(index);
        footer.Controls.Add(save, tools.Length > 0 ? 1 : 0, 0);
        footer.Margin = new Padding(0, 9, 0, 0);
        page.AddRow(footer, 46);
    }

    private static Surface Group() => new(Ui.Canvas, Ui.Line)
    {
        Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Margin = Padding.Empty, Padding = new Padding(13, 8, 13, 8)
    };

    private static TableLayoutPanel CreateList()
    {
        var list = Ui.Layout();
        list.Dock = DockStyle.Top;
        list.AutoSize = true;
        list.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        return list;
    }

    private static Surface ListCard(TableLayoutPanel list, Color? color = null, bool bordered = true)
    {
        var frame = new Surface(color ?? Ui.Canvas, bordered ? Ui.Line : Color.Empty)
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = bordered ? new Padding(7) : Padding.Empty
        };
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        scroll.Controls.Add(list);
        frame.Controls.Add(scroll);
        return frame;
    }

    private static void ClearList(TableLayoutPanel list)
    {
        foreach (Control control in list.Controls.Cast<Control>().ToArray())
            control.Dispose();
        list.RowCount = 0;
        list.RowStyles.Clear();
    }

    private Scenario? SelectedScenario => scenarioPicker.SelectedIndex < 0 ? null : scenarios[scenarioPicker.SelectedIndex];

    private void ReloadScenarios(int index)
    {
        scenarioPicker.BeginUpdate();
        scenarioPicker.Items.Clear();
        scenarioPicker.Items.AddRange(scenarios.Select(s => (object)s.Name).ToArray());
        scenarioPicker.SelectedIndex = Math.Max(0, Math.Min(index, scenarios.Count - 1));
        scenarioPicker.EndUpdate();
    }

    private void SelectMode(RadioButton option, bool useBudget)
    {
        if (!option.Checked || SelectedScenario is not { } scenario || scenario.DailyMinutes.HasValue == useBudget)
            return;
        scenarios[scenarioPicker.SelectedIndex] = scenario with { DailyMinutes = useBudget ? 90 : null };
        DrawTimeline();
        SetFeedback(0, "");
    }

    private void DrawBudget(int minutes)
    {
        if (SelectedScenario?.WeekMinutes is { } week)
        {
            var strip = Ui.Row();
            strip.Margin = new Padding(6, 8, 0, 12);
            for (int i = 0; i < 7; i++)
            {
                var cell = new Surface(Ui.Soft, radius: 7) { Width = 64, Height = 60, Margin = new Padding(0, 0, 6, 0) };
                var text = Ui.Label($"{ShortDays[i]}\n{week[i]}", 10, true, Ui.Purple);
                text.AutoSize = false;
                text.Dock = DockStyle.Fill;
                text.TextAlign = ContentAlignment.MiddleCenter;
                cell.Controls.Add(text);
                strip.Controls.Add(cell);
            }
            timeline.AddRow(strip);
            timeline.AddRow(Ui.Row(Ui.Button("Изменить минуты", EditWeek, Glyph.Edit), Ui.Button("Один лимит на все дни", () =>
            {
                if (SelectedScenario is not { } current) return;
                scenarios[scenarioPicker.SelectedIndex] = current with { WeekMinutes = null };
                DrawTimeline();
            })));
            return;
        }
        var input = new NumericUpDown
        {
            Minimum = 1, Maximum = 1440, Value = minutes,
            Width = 90, Margin = new Padding(12, 0, 7, 0), TextAlign = HorizontalAlignment.Center,
            AccessibleName = "Дневной лимит в минутах", Font = Ui.Font(11, FontStyle.Bold)
        };
        var duration = Ui.Label("", 10, true, Ui.Purple);
        duration.Margin = new Padding(8, 3, 0, 0);
        void UpdateMinutes()
        {
            if (SelectedScenario is not { DailyMinutes: not null } current)
                return;
            int value = (int)input.Value;
            scenarios[scenarioPicker.SelectedIndex] = current with { DailyMinutes = value };
            duration.Text = value < 60 ? "" : value % 60 == 0 ? $"= {value / 60} ч" : $"= {value / 60} ч {value % 60} мин";
        }
        input.ValueChanged += (_, _) => UpdateMinutes();
        UpdateMinutes();
        var amount = Ui.Row(Ui.Label("Время на день", 11, true), input, Ui.Label("мин"), duration);
        amount.Margin = new Padding(10, 10, 0, 12);
        timeline.AddRow(amount);
        var note = Ui.Label("Ребёнок сам выбирает, когда заниматься и делать перерывы.\nДля паузы нажмите Win + L. Лимит обновится в полночь.", 10, color: Ui.Muted);
        note.Margin = new Padding(10, 0, 0, 10);
        timeline.AddRow(note);
        var byDay = Ui.Button("По дням недели", EditWeek, Glyph.Calendar);
        byDay.Margin = new Padding(10, 0, 0, 6);
        timeline.AddRow(byDay);
    }

    private void DrawTimeline()
    {
        timeline.SuspendLayout();
        var scroll = (Panel)timeline.Parent!;
        var position = scroll.AutoScrollPosition;
        ClearList(timeline);
        if (SelectedScenario is { } scenario)
        {
            bool isActive = scenario.Id == activeScenario;
            active.Text = isActive ? "✓  Активный" : "Сделать активным";
            active.Selected = isActive;
            active.Invalidate();
            bool budget = scenario.DailyMinutes.HasValue;
            daily.Checked = budget;
            scheduled.Checked = !budget;
            addStage.Visible = addBreak.Visible = !budget;
            if (scenario.DailyMinutes is int minutes)
                DrawBudget(minutes);
            else
                DrawSessions(scenario);
            timelineNote.Visible = !budget && timelineNote.Text.Length > 0;
        }
        timeline.ResumeLayout(true);
        scroll.AutoScrollPosition = new Point(-position.X, -position.Y);
    }

    private void DrawSessions(Scenario scenario)
    {
        for (int i = 0; i < scenario.Sessions.Length; i++)
        {
            var session = scenario.Sessions[i];
            timeline.AddRow(Stage(i, session.UseMinutes, isBreak: false), 39);
            if (session.BreakMinutes > 0)
                timeline.AddRow(Stage(i, session.BreakMinutes, isBreak: true), 39);
        }

        if (scenario.Sessions.Length == 0)
        {
            var empty = Ui.Label("Добавьте занятие, чтобы составить план", 10, color: Ui.Muted);
            empty.Margin = new Padding(8);
            timeline.AddRow(empty);
        }
        timelineNote.Text = scenario.Sessions.LastOrDefault() is { BreakMinutes: > 0 }
            ? "Добавьте следующее занятие, чтобы включить последний перерыв в план." : "";
    }

    private Control Stage(int index, int minutes, bool isBreak)
    {
        var row = Ui.SingleRow();
        row.ColumnCount = 3;
        row.ColumnStyles.Clear();
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 32));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 37));
        var grip = Ui.IconButton("Переместить занятие", Glyph.Grip, width: 29);
        grip.Margin = new Padding(0, 0, 3, 0);
        grip.Cursor = Cursors.SizeNS;
        var move = new ContextMenuStrip();
        move.Items.Add("Переместить выше", null, (_, _) => MoveSession(index, index - 1));
        move.Items.Add("Переместить ниже", null, (_, _) => MoveSession(index, index + 1));
        grip.ContextMenuStrip = move;
        grip.Disposed += (_, _) => move.Dispose();
        grip.Click += (_, _) =>
        {
            selectedSession = index;
            move.Show(grip, new Point(0, grip.Height));
        };
        Point dragStart = Point.Empty;
        grip.MouseDown += (_, e) => dragStart = e.Location;
        grip.MouseMove += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || Math.Abs(e.Y - dragStart.Y) < SystemInformation.DragSize.Height / 2)
                return;
            draggedSession = index;
            try
            {
                grip.DoDragDrop("ControlTime", DragDropEffects.Move);
            }
            finally
            {
                draggedSession = null;
            }
        };
        row.AllowDrop = true;
        row.DragEnter += (_, e) => e.Effect = draggedSession is not null ? DragDropEffects.Move : DragDropEffects.None;
        row.DragDrop += (_, e) =>
        {
            if (draggedSession is int from)
                MoveSession(from, index);
        };
        row.Controls.Add(grip, 0, 0);

        var stage = new Surface(isBreak ? Ui.Cream : Ui.Soft, radius: 8)
        {
            Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 5), Padding = new Padding(10, 0, 6, 0)
        };
        var content = Ui.SingleRow();
        content.ColumnCount = 3;
        content.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56));
        var title = Ui.Label(isBreak ? "Перерыв" : "Занятие", 10, true, isBreak ? Ui.Amber : Ui.Ink);
        title.Anchor = AnchorStyles.Left;
        bool hours = isBreak && minutes % 60 == 0;
        bool changingUnit = false;
        var number = new NumericUpDown
        {
            Minimum = 1, Maximum = hours ? 24 : 1440, Value = hours ? minutes / 60 : minutes,
            Width = 75, Anchor = AnchorStyles.Right, Font = Ui.Font(10, FontStyle.Bold),
            Margin = new Padding(0, 0, 5, 0), TextAlign = HorizontalAlignment.Center,
            AccessibleName = isBreak ? "Длительность перерыва" : "Длительность занятия"
        };
        var unit = Ui.Button(hours ? "ч" : "мин", width: 53);
        unit.Anchor = AnchorStyles.Left;
        unit.Height = 30;
        unit.Margin = Padding.Empty;
        unit.Visible = isBreak;
        unit.Enabled = hours || minutes % 60 == 0;
        unit.AccessibleName = hours ? "Показать длительность в минутах" : "Показать длительность в часах";
        hints.SetToolTip(unit, "Сменить единицу измерения");
        number.Enter += (_, _) => selectedSession = index;
        number.ValueChanged += (_, _) =>
        {
            if (changingUnit || SelectedScenario is not { } scenario)
                return;
            int value = (int)number.Value * (hours ? 60 : 1);
            var old = scenario.Sessions[index];
            UpdateSession(index, isBreak ? old with { BreakMinutes = value } : old with { UseMinutes = value });
            unit.Enabled = hours || value % 60 == 0;
        };
        unit.Click += (_, _) =>
        {
            int value = (int)number.Value * (hours ? 60 : 1);
            if (value % 60 != 0)
                return;
            changingUnit = true;
            hours = !hours;
            number.Maximum = hours ? 24 : 1440;
            number.Value = hours ? value / 60 : value;
            unit.Text = hours ? "ч" : "мин";
            unit.AccessibleName = hours ? "Показать длительность в минутах" : "Показать длительность в часах";
            changingUnit = false;
        };
        content.Controls.Add(title, 0, 0);
        content.Controls.Add(number, 1, 0);
        content.Controls.Add(isBreak ? unit : Ui.Label("мин", 9, color: Ui.Muted), 2, 0);
        if (!isBreak)
            content.GetControlFromPosition(2, 0)!.Anchor = AnchorStyles.Left;
        stage.Controls.Add(content);
        row.Controls.Add(stage, 1, 0);
        var delete = Ui.IconButton(isBreak ? "Удалить перерыв" : "Удалить занятие", Glyph.Delete, () =>
        {
            if (SelectedScenario is not { } scenario)
                return;
            if (isBreak)
                UpdateSession(index, scenario.Sessions[index] with { BreakMinutes = 0 });
            else
                ReplaceSessions(scenario.Sessions.Where((_, i) => i != index).ToArray());
            selectedSession = Math.Min(index, (SelectedScenario?.Sessions.Length ?? 0) - 1);
            DrawTimeline();
        }, width: 33);
        delete.Margin = new Padding(4, 0, 0, 0);
        hints.SetToolTip(delete, delete.AccessibleName);
        row.Controls.Add(delete, 2, 0);
        return row;
    }

    private void UpdateSession(int index, SessionPlan plan)
    {
        if (SelectedScenario is not { } scenario)
            return;
        var sessions = scenario.Sessions.ToArray();
        sessions[index] = plan;
        ReplaceSessions(sessions);
    }

    private void ReplaceSessions(SessionPlan[] sessions)
    {
        int index = scenarioPicker.SelectedIndex;
        scenarios[index] = scenarios[index] with { Sessions = sessions };
    }

    private void MoveSession(int from, int to)
    {
        if (SelectedScenario is not { } scenario || from == to ||
            from < 0 || from >= scenario.Sessions.Length || to < 0 || to >= scenario.Sessions.Length)
            return;
        var sessions = scenario.Sessions.ToList();
        var session = sessions[from];
        sessions.RemoveAt(from);
        sessions.Insert(to, session);
        ReplaceSessions(sessions.ToArray());
        selectedSession = to;
        DrawTimeline();
    }

    private void AddSession()
    {
        if (SelectedScenario is not { } scenario)
            return;
        if (scenario.Sessions.Length == Settings.MaxSessions)
        {
            SetFeedback(0, $"Можно добавить до {Settings.MaxSessions} занятий.", true);
            return;
        }
        ReplaceSessions([.. scenario.Sessions, new SessionPlan(60, 0)]);
        selectedSession = scenario.Sessions.Length;
        DrawTimeline();
        if (timeline.Controls.Count > 0)
            ((Panel)timeline.Parent!).ScrollControlIntoView(timeline.Controls[timeline.Controls.Count - 1]);
        SetFeedback(0, "");
    }

    private void AddBreak()
    {
        if (SelectedScenario is not { } scenario)
            return;
        if (scenario.Sessions.Length == 0)
        {
            SetFeedback(0, "Сначала добавьте занятие.", true);
            return;
        }
        int index = Math.Max(0, Math.Min(selectedSession, scenario.Sessions.Length - 1));
        if (scenario.Sessions[index].BreakMinutes > 0)
            index = Array.FindIndex(scenario.Sessions, plan => plan.BreakMinutes == 0);
        if (index < 0)
        {
            SetFeedback(0, "У всех занятий уже есть перерывы.", true);
            return;
        }
        UpdateSession(index, scenario.Sessions[index] with { BreakMinutes = 20 });
        selectedSession = index;
        DrawTimeline();
        SetFeedback(0, "");
    }

    private void NameScenario(bool create)
    {
        if (create && scenarios.Count >= Settings.MaxScenarios)
        {
            SetFeedback(0, $"Можно сохранить до {Settings.MaxScenarios} сценариев.", true);
            return;
        }
        string current = SelectedScenario?.Name ?? "";
        var input = new TextBox
        {
            Dock = DockStyle.Top, MaxLength = 48, Text = create ? "" : current, AccessibleName = "Название",
            Margin = Padding.Empty
        };
        int index = create ? -1 : scenarioPicker.SelectedIndex;
        using var dialog = new ModalDialog(create ? "Новый сценарий" : "Название сценария", create ? "Создать" : "Сохранить");
        dialog.AddField(Ui.Label("Название"), 4);
        dialog.AddField(input);
        dialog.ValidateInput = () => input.Text.Trim().Length == 0 || scenarios.Where((_, i) => i != index)
                .Any(s => s.Name.Equals(input.Text.Trim(), StringComparison.OrdinalIgnoreCase))
            ? "Введите уникальное название сценария." : null;
        dialog.Shown += (_, _) => { input.Focus(); input.SelectAll(); };
        if (dialog.ShowOver(owner) != DialogResult.OK)
            return;

        if (create)
        {
            scenarios.Add(new Scenario(Guid.NewGuid(), input.Text.Trim(), []));
            index = scenarios.Count - 1;
        }
        else
            scenarios[index] = scenarios[index] with { Name = input.Text.Trim() };
        ReloadScenarios(index);
        SetFeedback(0, "");
    }

    private void RemoveScenario()
    {
        if (SelectedScenario is not { } scenario)
            return;
        if (scenario.Id == activeScenario)
        {
            SetFeedback(0, "Сначала выберите другой активный сценарий.", true);
            return;
        }
        using var dialog = new ModalDialog("Удалить сценарий?", "Удалить");
        var caption = Ui.Label($"«{scenario.Name}»");
        caption.MaximumSize = new Size(350, 0);
        dialog.AddField(caption);
        if (dialog.ShowOver(owner) != DialogResult.OK)
            return;
        int index = scenarioPicker.SelectedIndex;
        scenarios.RemoveAt(index);
        ReloadScenarios(index);
        SetFeedback(0, "");
    }

    private void DrawIntervals()
    {
        foreach (Control chip in days.Controls.Cast<Control>().ToArray())
            chip.Dispose();
        for (int i = 0; i < Days.Length; i++)
        {
            var day = Days[i];
            var chip = Ui.Button(ShortDays[i], () =>
            {
                dayFilter = dayFilter == day ? null : day;
                DrawIntervals();
                days.Controls[Array.IndexOf(Days, day)].Focus();
            }, width: 44);
            chip.AccessibleName = System.Globalization.CultureInfo.GetCultureInfo("ru-RU").DateTimeFormat.GetDayName(day);
            chip.Selected = dayFilter is { } filter ? filter == day : quietHours.Any(window => window.StartDay == day);
            days.Controls.Add(chip);
        }

        intervals.SuspendLayout();
        ClearList(intervals);
        foreach (var group in quietHours.GroupBy(window => (window.StartMinute, window.EndMinute))
                     .OrderBy(group => group.Key.StartMinute).ThenBy(group => group.Key.EndMinute))
        {
            if (dayFilter is { } filter && !group.Any(window => window.StartDay == filter))
                continue;
            var groupDays = Days.Where(day => group.Any(window => window.StartDay == day)).ToArray();
            intervals.AddRow(IntervalCard(group.Key.StartMinute, group.Key.EndMinute, groupDays));
            intervals.AddRow(Ui.Space(8), 8);
        }
        if (intervals.RowCount == 0)
        {
            var empty = Ui.Label(dayFilter is null ? "Запретные интервалы не заданы" : "На этот день запретов нет",
                10, color: Ui.Muted);
            empty.Margin = new Padding(0, 8, 0, 0);
            intervals.AddRow(empty);
        }
        intervals.ResumeLayout();
    }

    private Control IntervalCard(int start, int end, DayOfWeek[] groupDays)
    {
        var card = Group();
        card.BackColor = Color.FromArgb(247, 245, 253);
        var layout = CreateList();
        layout.ColumnCount = 3;
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        string title = groupDays.Length == 7 ? "Каждый день" : groupDays.SequenceEqual(Days.Take(5)) ? "Будни"
            : groupDays.SequenceEqual(Days.Skip(5)) ? "Выходные"
            : string.Join(", ", groupDays.Select(day => ShortDays[Array.IndexOf(Days, day)]));
        layout.Controls.Add(Ui.Label(title, 11, true), 0, 0);
        var edit = Ui.IconButton("Изменить интервал", Glyph.Edit, () => EditInterval(start, end));
        var delete = Ui.IconButton("Удалить интервал", Glyph.Delete, () =>
        {
            quietHours.RemoveAll(window => window.StartMinute == start && window.EndMinute == end);
            DrawIntervals();
            SetFeedback(1, "");
        });
        delete.Margin = Padding.Empty;
        hints.SetToolTip(edit, edit.AccessibleName);
        hints.SetToolTip(delete, delete.AccessibleName);
        layout.Controls.Add(edit, 1, 0);
        layout.Controls.Add(delete, 2, 0);
        var timeRange = Ui.Label($"{Ui.Time(start)} – {Ui.Time(end)}", 23, true, Ui.Purple);
        layout.Controls.Add(timeRange, 0, 1);
        layout.SetColumnSpan(timeRange, 3);
        if (EndHint(start, end) is { } endHint)
        {
            var label = Ui.Label("☾  " + endHint, 9, color: Ui.Muted);
            layout.Controls.Add(label, 0, 2);
            layout.SetColumnSpan(label, 3);
        }
        card.Controls.Add(layout);
        return card;
    }

    private static string? EndHint(int start, int end) => start == end ? "Доступ закрыт на 24 часа"
        : start > end ? end < 12 * 60 ? "До утра следующего дня" : "До следующего дня" : null;

    private void EditInterval(int? previousStart, int? previousEnd)
    {
        bool editing = previousStart is not null;
        var selected = editing ? quietHours.Where(window => window.StartMinute == previousStart && window.EndMinute == previousEnd)
            .Select(window => window.StartDay).ToHashSet()
            : dayFilter is { } filter ? [filter] : Days.Take(5).ToHashSet();
        using var dialog = new ModalDialog(editing ? "Изменить интервал" : "Добавить интервал",
            editing ? "Сохранить" : "Добавить");
        var picker = Ui.Row();
        for (int i = 0; i < Days.Length; i++)
        {
            var day = Days[i];
            var chip = Ui.Button(ShortDays[i], width: 45);
            chip.Margin = new Padding(0, 0, 5, 0);
            chip.Selected = selected.Contains(day);
            chip.AccessibleName = System.Globalization.CultureInfo.GetCultureInfo("ru-RU").DateTimeFormat.GetDayName(day);
            chip.Click += (_, _) =>
            {
                if (!selected.Add(day))
                    selected.Remove(day);
                chip.Selected = selected.Contains(day);
            };
            picker.Controls.Add(chip);
        }
        dialog.AddField(picker);
        var start = Ui.TimeInput(previousStart ?? 20 * 60);
        var end = Ui.TimeInput(previousEnd ?? 10 * 60);
        start.AccessibleName = "Начало интервала";
        end.AccessibleName = "Конец интервала";
        var schedule = Ui.Layout();
        schedule.AutoSize = true;
        schedule.ColumnCount = 2;
        schedule.ColumnStyles.Clear();
        schedule.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40));
        schedule.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        schedule.Controls.Add(Ui.Label("С"), 0, 0);
        schedule.Controls.Add(start, 1, 0);
        schedule.Controls.Add(Ui.Label("До"), 0, 1);
        schedule.Controls.Add(end, 1, 1);
        var hint = Ui.Label("", 9, color: Ui.Muted);
        void UpdateHint() => hint.Text = EndHint(Ui.Minute(start), Ui.Minute(end)) ?? "";
        start.ValueChanged += (_, _) => UpdateHint();
        end.ValueChanged += (_, _) => UpdateHint();
        UpdateHint();
        dialog.AddField(schedule, 3);
        dialog.AddField(hint);

        List<QuietHours> BuildWindows() => quietHours
            .Where(window => !editing || window.StartMinute != previousStart || window.EndMinute != previousEnd)
            .Concat(Days.Where(selected.Contains).Select(day => new QuietHours(day, Ui.Minute(start), Ui.Minute(end))))
            .Distinct().ToList();
        dialog.ValidateInput = () => selected.Count == 0 ? "Выберите хотя бы один день."
            : BuildWindows().Count > 168 ? "Можно сохранить до 168 запретных интервалов." : null;
        if (dialog.ShowOver(owner) != DialogResult.OK)
            return;
        var updated = BuildWindows();
        quietHours.Clear();
        quietHours.AddRange(updated);
        if (dayFilter is { } current && !selected.Contains(current))
            dayFilter = null;
        DrawIntervals();
        SetFeedback(1, "");
    }

    private void Save(int page, bool reset = false)
    {
        Settings settings;
        try
        {
            string zone = (timeZone.SelectedItem as TimeZoneInfo)?.Id
                ?? throw new InvalidDataException("Выберите часовой пояс на экране «Выключение».");
            int? cutoff = dailyShutdown.Checked ? Ui.Minute(shutdownTime) : null;
            settings = new Settings([], quietHours.ToArray(), Guid.Empty, zone, scenarios.ToArray(),
                activeScenario, powerOff.Checked, cutoff, (int)passwordSeconds.Value,
                autoPause.Checked, warnings.Checked, autoUpdate.Checked).WithActiveSessions();
        }
        catch (InvalidDataException error)
        {
            SetFeedback(page, error.Message, true);
            return;
        }

        string description = reset || settings.StartsNewPlan(savedSettings)
            ? "Активный сценарий начнётся заново на сегодня."
            : "Подтвердите изменения паролем родителя.";
        using var prompt = new PasswordForm("Применить настройки", "Сохранить", description: description);
        prompt.SubmitAsync = async () =>
        {
            var response = await send(new Request("save", prompt.TakePassword(), settings, reset));
            if (response.Error is null)
                savedSettings = settings;
            return response.Error;
        };
        if (prompt.ShowOver(owner) == DialogResult.OK)
            SetFeedback(page, "Настройки сохранены.");
    }

    private void SetFeedback(int page, string message, bool error = false)
    {
        feedback[page].ForeColor = error ? Ui.Error : Ui.Green;
        feedback[page].Text = message;
        feedback[page].Visible = message.Length > 0;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            hints.Dispose();
        base.Dispose(disposing);
    }
}
