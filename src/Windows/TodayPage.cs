using System.ComponentModel;

namespace ControlTime;

internal sealed class TodayPage : UserControl
{
    private readonly Label badgeText = Ui.Label("", 10, true);
    private readonly Surface badge = new(Ui.Lavender, radius: 8)
    {
        Height = 32, Margin = Padding.Empty, Padding = new Padding(5, 3, 5, 3)
    };
    private readonly Surface timerCard = new(Ui.Mint, Ui.Line)
    {
        Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(4)
    };
    private readonly Label timerTitle = Ui.Label("", 12, true);
    private readonly Label time = Ui.Label("", 49, true);
    private readonly Label timerDetail = Ui.Label("", 11, color: Ui.Muted);
    private readonly Meter meter = new() { Dock = DockStyle.Fill, Margin = Padding.Empty };
    private readonly Label noticeTitle = Ui.Label("", 19, true);
    private readonly Label noticeDetail = Ui.Label("", 11, color: Ui.Muted);
    private readonly StatusIcon noticeIcon = new() { Size = new Size(58, 58), Anchor = AnchorStyles.Left };
    private readonly TableLayoutPanel countdown = Ui.Layout(18);
    private readonly TableLayoutPanel notice = Ui.SingleRow(18);
    private readonly Label enforcement = Ui.Label("", 10, color: Ui.Muted);
    private readonly Label feedback = Ui.Label("", 9, color: Ui.Error);
    private readonly FlowLayoutPanel chips = Ui.Row();
    private readonly UiButton previous = Ui.IconButton("Предыдущие этапы", Glyph.Previous, width: 30);
    private readonly UiButton next = Ui.IconButton("Следующие этапы", Glyph.Next, width: 30);
    private readonly Label planHeading = Ui.Label("План на сегодня", 12, true);
    private readonly UiButton pause = Ui.Button("Пауза · заблокировать ПК", glyph: Glyph.Pause, primary: true, width: 265);
    private readonly UiButton action = Ui.Button("", width: 200);
    private readonly TextBox password = PasswordForm.PasswordInput();
    private readonly UiButton signIn = Ui.Button("Войти", primary: true, width: 110);
    private readonly TableLayoutPanel login = Ui.SingleRow();
    private PlanStep[] plan = [];
    private int planStart;
    private int shownSteps;

    public TodayPage(Action activateParent, Action activateChild, Action setup, Func<string, Task<string?>> submitPassword)
    {
        Dock = DockStyle.Fill;
        var root = Ui.Layout();
        var header = Ui.SingleRow();
        header.ColumnCount = 2;
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var heading = Ui.Heading("Сегодня");
        heading.Anchor = AnchorStyles.Left;
        badge.Anchor = AnchorStyles.Right;
        badgeText.Dock = DockStyle.Fill;
        badgeText.AutoSize = false;
        badgeText.TextAlign = ContentAlignment.MiddleCenter;
        badge.Controls.Add(badgeText);
        header.Controls.Add(heading, 0, 0);
        header.Controls.Add(badge, 1, 0);
        root.AddRow(header, 47);
        root.AddRow(timerCard, 183);

        countdown.AddRow(timerTitle);
        time.Margin = new Padding(0, -8, 0, -4);
        countdown.AddRow(time);
        timerDetail.Dock = DockStyle.Fill;
        timerDetail.AutoSize = false;
        timerDetail.AutoEllipsis = true;
        countdown.AddRow(timerDetail, 29);
        countdown.AddRow(meter, 12);
        countdown.AddRow(Ui.Space(0), -1);
        timerCard.Controls.Add(countdown);

        notice.ColumnCount = 2;
        notice.ColumnStyles.Clear();
        notice.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        notice.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        notice.Controls.Add(noticeIcon, 0, 0);
        var noticeCopy = Ui.Layout();
        noticeCopy.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        noticeCopy.AutoSize = true;
        noticeCopy.AddRow(noticeTitle);
        noticeCopy.AddRow(noticeDetail);
        notice.Controls.Add(noticeCopy, 1, 0);
        timerCard.Controls.Add(notice);
        notice.SizeChanged += (_, _) =>
        {
            int width = Math.Max(100, notice.ClientSize.Width - notice.Padding.Horizontal - 72);
            noticeTitle.MaximumSize = noticeDetail.MaximumSize = new Size(width, 0);
        };

        enforcement.Margin = new Padding(0, 7, 0, 0);
        root.AddRow(enforcement);
        root.AddRow(Ui.Space(11), 11);
        root.AddRow(planHeading);

        var planRow = Ui.SingleRow();
        planRow.ColumnCount = 2;
        planRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        chips.AutoSize = false;
        chips.Dock = DockStyle.Fill;
        chips.Margin = new Padding(0, 2, 0, 0);
        var arrows = Ui.Row(previous, next);
        arrows.Margin = new Padding(4, 2, 0, 0);
        previous.Margin = new Padding(0, 0, 4, 0);
        next.Margin = Padding.Empty;
        planRow.Controls.Add(chips, 0, 0);
        planRow.Controls.Add(arrows, 1, 0);
        previous.Click += (_, _) =>
        {
            planStart = Math.Max(0, planStart - Math.Max(1, shownSteps));
            DrawPlan();
        };
        next.Click += (_, _) =>
        {
            planStart = Math.Min(plan.Length - 1, planStart + Math.Max(1, shownSteps));
            DrawPlan();
        };
        planRow.SizeChanged += (_, _) => DrawPlan();
        root.AddRow(planRow, 38);
        root.AddRow(Ui.Space(0), -1);
        root.AddRow(feedback);
        action.Dock = DockStyle.Fill;
        action.Margin = new Padding(0, 9, 0, 0);
        action.Click += (_, _) =>
        {
            switch (action.Symbol)
            {
                case Glyph.Play: activateChild(); break;
                case Glyph.Add: setup(); break;
                default: activateParent(); break;
            }
        };
        var passwordField = PasswordForm.PasswordField(password);
        login.ColumnCount = 3;
        login.ColumnStyles.Clear();
        login.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        login.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        login.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var label = Ui.Label("Пароль родителя");
        label.Anchor = AnchorStyles.Left;
        label.Margin = new Padding(0, 0, 10, 0);
        login.Controls.Add(label, 0, 0);
        login.Controls.Add(passwordField, 1, 0);
        signIn.Margin = new Padding(10, 0, 0, 0);
        signIn.Dock = DockStyle.Fill;
        login.Controls.Add(signIn, 2, 0);
        login.Visible = false;
        password.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter)
                return;
            e.SuppressKeyPress = true;
            signIn.PerformClick();
        };
        signIn.Click += async (_, _) =>
        {
            string value = password.Text;
            password.Clear();
            signIn.Text = "Проверка…";
            signIn.Enabled = false;
            feedback.Text = "";
            try
            {
                string? error = value.Length == 0 ? "Введите пароль ControlTime." : await submitPassword(value);
                if (login.Visible)
                    feedback.Text = error ?? "";
            }
            catch (Exception error)
            {
                feedback.Text = ServiceChannel.DescribeFailure(error);
            }
            finally
            {
                signIn.Text = "Войти";
                signIn.Enabled = true;
                if (login.Visible)
                    password.Focus();
            }
        };
        var footer = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 9, 0, 0) };
        pause.Dock = DockStyle.Left;
        pause.Visible = false;
        pause.Click += (_, _) =>
        {
            if (!Sessions.LockWorkStation())
                ShowFeedback("Не удалось заблокировать компьютер. Для паузы нажмите Win + L.");
        };
        footer.Controls.Add(action);
        footer.Controls.Add(pause);
        footer.Controls.Add(login);
        root.AddRow(footer, 46);
        Controls.Add(root);
    }

    public void FocusPassword() => password.Focus();
    public void ShowFeedback(string message) => feedback.Text = message;

    public void Apply(Status status, bool connected)
    {
        var timer = status.Timer;
        var settings = status.Settings;
        var scenario = settings?.GetScenarios().FirstOrDefault(s => s.Id == settings.GetActiveScenarioId());
        var sessions = settings?.Sessions ?? [];
        int? budget = scenario?.DailyMinutes;
        if (budget.HasValue && timer != null)
            budget = timer.DurationSeconds / 60;
        bool isBreak = timer?.Restriction == AccessRestriction.Break;
        bool denied = status.Blocked || timer is { Restriction: not AccessRestriction.None };
        bool showTimer = connected && !status.ParentMode && timer is { DurationSeconds: > 0 } && (isBreak || !denied);

        countdown.Visible = showTimer;
        notice.Visible = !showTimer;
        if (!status.Configured || !connected && !status.Blocked)
        {
            SetBadge(connected ? "Первый запуск" : "Подключение", Color.White, Ui.Muted);
            SetNotice(connected ? "Настройка ControlTime" : "Подключение к службе", status.Message, Glyph.Clock);
        }
        else if (status.ParentMode)
        {
            SetBadge("Родительский режим", Ui.Ink, Ui.Lavender);
            SetNotice("Лимит на паузе", "Детское время не расходуется", Glyph.Pause);
        }
        else if (showTimer && timer is not null)
        {
            SetBadge(status.Idle ? "Ⅱ  Автопауза" : isBreak ? "Ⅱ  Перерыв" : "✓  Детский режим", isBreak ? Ui.Amber : Color.White,
                isBreak ? Color.FromArgb(255, 227, 184) : Ui.Green);
            timerCard.BackColor = isBreak ? Ui.Cream : Ui.Mint;
            bool followedByBreak = timer.Session < sessions.Length - 1 && sessions[timer.Session].BreakMinutes > 0;
            timerTitle.Text = budget.HasValue ? "Осталось на сегодня" : isBreak ? "До конца перерыва" : followedByBreak ? "До перерыва" : "До конца занятия";
            var left = TimeSpan.FromSeconds(timer.SecondsLeft);
            time.Text = left.TotalHours >= 1 ? $"{(int)left.TotalHours:00}:{left.Minutes:00}:{left.Seconds:00}"
                : $"{left.Minutes:00}:{left.Seconds:00}";
            time.ForeColor = isBreak ? Ui.Amber : Ui.Green;
            timerDetail.Text = budget.HasValue ? $"Дневной лимит — {budget} мин" : isBreak && timer.Session + 1 < sessions.Length
                ? $"Следующее занятие — {sessions[timer.Session + 1].UseMinutes} мин"
                : $"Сценарий «{scenario?.Name}»";
            if (timer.BonusMinutes > 0 && !isBreak)
                timerDetail.Text = $"+{timer.BonusMinutes} мин сегодня · всего {timer.DurationSeconds / 60} мин";
            if (status.Idle)
                timerDetail.Text = "Для продолжения пошевелите мышью";
            meter.Set(timer.SecondsLeft, timer.DurationSeconds, isBreak);
        }
        else if (denied)
        {
            SetBadge("Доступ закрыт", Ui.Amber, Color.FromArgb(255, 227, 184));
            var (title, detail) = timer?.Restriction switch
            {
                AccessRestriction.DayComplete => ("Детское время закончилось", "Дневной лимит обновится в полночь"),
                AccessRestriction.QuietHours => ("Запретные часы", "Сейчас действует запрет по расписанию"),
                AccessRestriction.DailyShutdown => ("Ежедневное выключение", "Ограничение действует до полуночи"),
                _ => ("Доступ закрыт", status.Message)
            };
            SetNotice(title, detail, Glyph.Lock);
        }
        else
        {
            SetBadge("✓  Детский режим", Color.White, Ui.Green);
            string title = budget.HasValue ? "Дневной лимит" : sessions.Length == 0 ? "Без лимита занятий" : "Детский режим";
            SetNotice(title, scenario is not null ? $"Сценарий «{scenario.Name}»" : status.Message, Glyph.Clock, Ui.Mint);
        }

        enforcement.Text = connected && !status.ParentMode && timer?.EnforcementSeconds is int seconds
            ? $"{(timer.ShutDown ? "Выключение" : "Выход из Windows")} через {seconds} с" : "";
        enforcement.Visible = enforcement.Text.Length != 0;
        if (login.Visible && !status.Blocked)
        {
            password.Clear();
            feedback.Text = "";
        }
        login.Visible = status.Blocked;
        action.Visible = !status.Blocked;
        action.Text = !status.Configured ? "Задать пароль родителя" : status.ParentMode ? "Вернуться в детский режим"
            : "Родительский режим";
        action.Symbol = !status.Configured ? Glyph.Add : status.ParentMode ? Glyph.Play : Glyph.People;
        action.Enabled = connected || status.Configured;
        action.Invalidate();
        pause.Visible = connected && budget.HasValue && !denied && !status.ParentMode;
        planHeading.Text = budget.HasValue ? "Дневной лимит" : "План на сегодня";
        SetPlan(sessions, timer, status.ParentMode, budget);
    }

    private void SetBadge(string text, Color color, Color background)
    {
        badgeText.Text = text;
        badgeText.ForeColor = color;
        badge.BackColor = background;
        badge.Width = TextRenderer.MeasureText(text, badgeText.Font).Width + LogicalToDeviceUnits(20);
    }

    private void SetNotice(string title, string detail, Glyph glyph, Color? color = null)
    {
        timerCard.BackColor = color ?? Ui.Soft;
        noticeTitle.Text = title;
        noticeDetail.Text = detail;
        noticeIcon.Symbol = glyph;
    }

    private void SetPlan(SessionPlan[] sessions, ScheduleTimer? timer, bool parent, int? budget)
    {
        var steps = new List<PlanStep>();
        int index = timer?.Session ?? 0;
        bool isBreak = timer?.Restriction == AccessRestriction.Break;
        bool finished = timer?.Restriction == AccessRestriction.DayComplete;
        bool active = !parent && timer?.Restriction == AccessRestriction.None;
        if (budget is int minutes)
            steps.Add(new($"{minutes} мин в день · обновление в 00:00", false, finished, active));
        for (int i = 0; i < sessions.Length; i++)
        {
            bool done = finished || i < index || i == index && isBreak;
            steps.Add(new($"{sessions[i].UseMinutes + (i == index ? timer?.BonusMinutes ?? 0 : 0)} мин", false, done, active && i == index));
            if (i < sessions.Length - 1 && sessions[i].BreakMinutes > 0)
                steps.Add(new($"Перерыв {Ui.BreakDuration(sessions[i].BreakMinutes)}", true, finished || i < index,
                    !parent && isBreak && i == index));
        }

        if (plan.SequenceEqual(steps))
            return;

        int current = steps.FindIndex(step => step.Active);
        if (plan.Length != steps.Count)
            planStart = 0;
        if (current >= 0 && (current < planStart || current >= planStart + shownSteps))
            planStart = Math.Max(0, current - 1);
        plan = steps.ToArray();
        DrawPlan();
    }

    private void DrawPlan()
    {
        chips.SuspendLayout();
        foreach (Control control in chips.Controls.Cast<Control>().ToArray())
            control.Dispose();

        if (plan.Length == 0)
        {
            var empty = Ui.Label("Занятия не запланированы", 10, color: Ui.Muted);
            empty.Margin = new Padding(0, 6, 0, 0);
            chips.Controls.Add(empty);
        }
        shownSteps = 0;
        int available = chips.Parent?.ClientSize.Width ?? 0;
        int arrowWidth = LogicalToDeviceUnits(22);
        int pagerWidth = LogicalToDeviceUnits(72);
        var widths = plan.Select(step => Math.Max(LogicalToDeviceUnits(step.Break ? 123 : 98),
            TextRenderer.MeasureText(step.DisplayText, Ui.Font(9, step.Active ? FontStyle.Bold : FontStyle.Regular)).Width
            + LogicalToDeviceUnits(20))).ToArray();
        bool paged = planStart > 0 || widths.Sum() + Math.Max(0, widths.Length - 1) * arrowWidth > available;
        int remaining = available - (paged ? pagerWidth : 0);

        for (int i = planStart; i < plan.Length; i++)
        {
            int required = widths[i] + (shownSteps > 0 ? arrowWidth : 0);
            if (shownSteps > 0 && required > remaining)
                break;

            var step = plan[i];
            if (shownSteps > 0)
            {
                var arrow = Ui.Label("→", 10, color: Ui.Muted);
                arrow.AutoSize = false;
                arrow.Size = new Size(arrowWidth, LogicalToDeviceUnits(30));
                arrow.TextAlign = ContentAlignment.MiddleCenter;
                chips.Controls.Add(arrow);
            }

            var chip = new Surface(step.Active ? step.Break ? Color.FromArgb(255, 227, 184) : Ui.Lavender
                : Color.FromArgb(234, 231, 245), radius: 8)
            {
                Width = widths[i], Height = LogicalToDeviceUnits(30), Margin = Padding.Empty, Padding = new Padding(4, 2, 4, 2)
            };
            var label = Ui.Label(step.DisplayText, 9, step.Active, step.Active ? step.Break ? Ui.Amber : Ui.Purple : Ui.Ink);
            label.AutoSize = false;
            label.Dock = DockStyle.Fill;
            label.TextAlign = ContentAlignment.MiddleCenter;
            chip.Controls.Add(label);
            chips.Controls.Add(chip);
            remaining -= required;
            shownSteps++;
        }
        previous.Visible = next.Visible = paged;
        previous.Enabled = planStart > 0;
        next.Enabled = planStart + shownSteps < plan.Length;
        chips.ResumeLayout();
    }

    private sealed record PlanStep(string Text, bool Break, bool Done, bool Active)
    {
        public string DisplayText => Done ? Text + " ✓" : Text;
    }

    private sealed class StatusIcon : Control
    {
        private Glyph symbol;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal Glyph Symbol
        {
            get => symbol;
            set
            {
                if (symbol == value)
                    return;
                symbol = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Ui.PaintSurface(e.Graphics, ClientRectangle, Ui.Lavender, Color.Empty, Width / 2);
            Ui.DrawGlyph(e.Graphics, Symbol, ClientRectangle, Ui.Purple, 21);
        }
    }

    private sealed class Meter : Control
    {
        private double fraction;
        private bool isBreak;

        public void Set(int left, int duration, bool onBreak)
        {
            double value = duration == 0 ? 0 : (double)left / duration;
            if (value == fraction && onBreak == isBreak)
                return;
            fraction = value;
            isBreak = onBreak;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Ui.PaintSurface(e.Graphics, ClientRectangle, isBreak ? Color.FromArgb(248, 221, 175) : Ui.Lavender, Color.Empty, 8);
            var progress = new Rectangle(0, 0, (int)Math.Round(fraction * Width), Height);
            Ui.PaintSurface(e.Graphics, progress, isBreak ? Color.FromArgb(201, 111, 28) : Ui.Purple, Color.Empty, 8);
        }
    }
}
