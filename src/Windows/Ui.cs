using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace ControlTime;

internal enum Glyph
{
    None = 0, Home = 0xE80F, Calendar = 0xE787, Clock = 0xE823, Power = 0xE7E8,
    People = 0xE716, Lock = 0xE72E, Pause = 0xE769, Play = 0xE768, Check = 0xE73E,
    Add = 0xE710, Delete = 0xE74D, Grip = 0xE76F, Eye = 0xE890, Hide = 0xED1A,
    Previous = 0xE76B, Next = 0xE76C, Arrow = 0xE8AD, Key = 0xE8D7, More = 0xE712, Edit = 0xE70F
}

internal static class Ui
{
    public static readonly Color Canvas = Color.FromArgb(250, 249, 253);
    public static readonly Color Rail = Color.FromArgb(239, 237, 252);
    public static readonly Color Ink = Color.FromArgb(21, 17, 47);
    public static readonly Color Muted = Color.FromArgb(92, 87, 118);
    public static readonly Color Line = Color.FromArgb(217, 211, 239);
    public static readonly Color Purple = Color.FromArgb(86, 54, 213);
    public static readonly Color Lavender = Color.FromArgb(224, 214, 253);
    public static readonly Color Soft = Color.FromArgb(241, 236, 253);
    public static readonly Color Green = Color.FromArgb(9, 114, 68);
    public static readonly Color Mint = Color.FromArgb(230, 247, 237);
    public static readonly Color Amber = Color.FromArgb(151, 70, 5);
    public static readonly Color Cream = Color.FromArgb(255, 242, 222);
    public static readonly Color Error = Color.FromArgb(171, 37, 58);
    private static readonly Dictionary<(float, FontStyle), Font> Fonts = [];
    public static readonly Icon AppIcon = CreateIcon();

    public static Font Font(float size = 10, FontStyle style = FontStyle.Regular)
    {
        if (!Fonts.TryGetValue((size, style), out var font))
            Fonts[(size, style)] = font = new Font("Segoe UI", size, style);
        return font;
    }

    public static Label Label(string text, float size = 10, bool bold = false, Color? color = null) => new()
    {
        Text = text, AutoSize = true, ForeColor = color ?? Ink,
        Font = Font(size, bold ? FontStyle.Bold : FontStyle.Regular), Margin = Padding.Empty
    };

    public static Label Heading(string text) => Label(text, 20, true);

    public static TableLayoutPanel Layout(int padding = 0) => new()
    {
        Dock = DockStyle.Fill, ColumnCount = 1, Margin = Padding.Empty, Padding = new Padding(padding),
        ColumnStyles = { new ColumnStyle(SizeType.Percent, 100) }
    };

    public static TableLayoutPanel SingleRow(int padding = 0)
    {
        var layout = Layout(padding);
        layout.RowCount = 1;
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        return layout;
    }

    public static void AddRow(this TableLayoutPanel layout, Control control, int height = 0)
    {
        var style = height switch
        {
            > 0 => new RowStyle(SizeType.Absolute, height),
            < 0 => new RowStyle(SizeType.Percent, 100),
            _ => new RowStyle(SizeType.AutoSize)
        };
        int index = layout.RowCount++;
        layout.RowStyles.Add(style);
        layout.Controls.Add(control, 0, index);
    }

    public static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = Padding.Empty, WrapContents = false
        };
        row.Controls.AddRange(controls);
        return row;
    }

    public static Panel Space(int height) => new() { Height = height, Margin = Padding.Empty };

    public static UiButton Button(string text, Action? clicked = null, Glyph glyph = Glyph.None,
        bool primary = false, int width = 0)
    {
        var button = new UiButton
        {
            Text = text, Symbol = glyph, Primary = primary, AutoSize = width == 0,
            Width = width, Height = 34, Margin = new Padding(0, 0, 8, 0)
        };
        if (clicked is not null)
            button.Click += (_, _) => clicked();
        return button;
    }

    public static UiButton IconButton(string name, Glyph glyph, Action? clicked = null, int width = 34)
    {
        var button = Button("", clicked, glyph, width: width);
        button.AccessibleName = name;
        return button;
    }

    public static DateTimePicker TimeInput(int minute) => new()
    {
        Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true,
        Width = 104, Font = Font(11, FontStyle.Bold), Value = DateTime.Today.AddMinutes(minute)
    };

    public static int Minute(DateTimePicker input) => input.Value.Hour * 60 + input.Value.Minute;
    public static string Time(int minute) => $"{minute / 60:00}:{minute % 60:00}";
    public static string BreakDuration(int minutes) => minutes >= 60 && minutes % 60 == 0
        ? $"{minutes / 60} ч" : $"{minutes} мин";

    public static GraphicsPath Rounded(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        int size = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        if (size <= 0)
            return path;
        path.AddArc(bounds.Left, bounds.Top, size, size, 180, 90);
        path.AddArc(bounds.Right - size, bounds.Top, size, size, 270, 90);
        path.AddArc(bounds.Right - size, bounds.Bottom - size, size, size, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - size, size, size, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void PaintSurface(Graphics graphics, Rectangle bounds, Color fill, Color border, int radius)
    {
        if (bounds.Width <= 1 || bounds.Height <= 1)
            return;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        bounds.Width--;
        bounds.Height--;
        using var shape = Rounded(bounds, radius);
        using var brush = new SolidBrush(fill);
        graphics.FillPath(brush, shape);
        if (!border.IsEmpty)
        {
            using var pen = new Pen(border);
            graphics.DrawPath(pen, shape);
        }
    }

    public static void DrawGlyph(Graphics graphics, Glyph symbol, Rectangle area, Color color, float size = 12)
    {
        if (symbol == Glyph.Grip)
        {
            using var brush = new SolidBrush(color);
            for (int row = -1; row <= 1; row++)
            {
                int y = area.Top + area.Height / 2 + row * 4 - 1;
                graphics.FillEllipse(brush, area.Left + area.Width / 2 - 3, y, 2, 2);
                graphics.FillEllipse(brush, area.Left + area.Width / 2 + 1, y, 2, 2);
            }
            return;
        }
#if NETFRAMEWORK
        // Windows 7 does not include Segoe MDL2 Assets.
        using var font = new Font("Segoe UI Symbol", size);
        string icon = symbol switch
        {
            Glyph.Home => "⌂", Glyph.Calendar => "▦", Glyph.Clock => "◷", Glyph.Power => "○",
            Glyph.People => "♟", Glyph.Lock => "◆", Glyph.Pause => "Ⅱ", Glyph.Play => "▶",
            Glyph.Check => "✓", Glyph.Add => "+", Glyph.Delete => "×", Glyph.Eye => "◉",
            Glyph.Hide => "⊘", Glyph.Previous => "‹", Glyph.Next => "›", Glyph.Arrow => "→",
            Glyph.Key => "⚿", Glyph.More => "…", Glyph.Edit => "✎", _ => ""
        };
#else
        using var font = new Font("Segoe MDL2 Assets", size);
        string icon = ((char)symbol).ToString();
#endif
        TextRenderer.DrawText(graphics, icon, font, area, color,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    private static Icon CreateIcon()
    {
        using var image = new Bitmap(32, 32);
        using (var graphics = Graphics.FromImage(image))
        {
            PaintSurface(graphics, new Rectangle(0, 0, 32, 32), Purple, Color.Empty, 8);
            using var pen = new Pen(Color.White, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            graphics.DrawEllipse(pen, 6, 6, 19, 19);
            graphics.DrawLines(pen, [new Point(16, 10), new Point(16, 16), new Point(21, 19)]);
        }
        IntPtr handle = image.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(handle).Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}

internal sealed class Surface : Panel
{
    private readonly Color border;
    private readonly int radius;

    public Surface(Color fill, Color border = default, int radius = 11)
    {
        BackColor = fill;
        this.border = border;
        this.radius = radius;
        DoubleBuffered = true;
        ResizeRedraw = true;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Ui.Canvas);
        Ui.PaintSurface(e.Graphics, ClientRectangle, BackColor, border, LogicalToDeviceUnits(radius));
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Width <= 1 || Height <= 1)
            return;
        using var shape = Ui.Rounded(ClientRectangle, LogicalToDeviceUnits(radius));
        var previous = Region;
        Region = new Region(shape);
        previous?.Dispose();
    }
}

internal sealed class UiButton : Button
{
    private bool hovered;
    private bool selected;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Glyph Symbol { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Primary { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool AlignLeft { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Positive { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Selected
    {
        get => selected;
        set
        {
            if (selected == value)
                return;
            selected = value;
            Invalidate();
        }
    }

    public UiButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        Font = Ui.Font();
        MinimumSize = new Size(0, 34);
        DoubleBuffered = true;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        int text = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
        return new Size(Math.Max(Width, text + LogicalToDeviceUnits(Symbol == Glyph.None ? 24 : 47)),
            Math.Max(Height, LogicalToDeviceUnits(34)));
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        hovered = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hovered = false;
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Color background = Parent?.BackColor ?? Ui.Canvas;
        e.Graphics.Clear(background);
        Color fill = Primary && Enabled ? Ui.Purple
            : Selected && Enabled ? Positive ? Ui.Mint : Ui.Lavender
            : hovered && Enabled ? Ui.Soft : AlignLeft ? background : Ui.Canvas;
        if (Primary && hovered && Enabled)
            fill = Color.FromArgb(69, 38, 191);
        Color color = !Enabled ? Ui.Muted : Primary ? Color.White : Selected ? Positive ? Ui.Green : Ui.Purple : Ui.Ink;
        Color outline = Primary && Enabled || Selected || AlignLeft ? Color.Empty : Ui.Line;
        Ui.PaintSurface(e.Graphics, ClientRectangle, fill, outline, LogicalToDeviceUnits(8));

        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        var box = Rectangle.Inflate(ClientRectangle, -LogicalToDeviceUnits(7), 0);
        if (Symbol != Glyph.None && string.IsNullOrEmpty(Text))
            Ui.DrawGlyph(e.Graphics, Symbol, box, color);
        else
        {
            if (Symbol != Glyph.None)
            {
                int glyphWidth = LogicalToDeviceUnits(22);
                int textWidth = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
                int left = AlignLeft ? box.Left : Math.Max(box.Left, (Width - textWidth - glyphWidth) / 2);
                Ui.DrawGlyph(e.Graphics, Symbol, new Rectangle(left, 0, glyphWidth, Height), color);
                box = Rectangle.FromLTRB(left + glyphWidth, box.Top, box.Right, box.Bottom);
            }
            else if (!AlignLeft)
                flags |= TextFormatFlags.HorizontalCenter;
            TextRenderer.DrawText(e.Graphics, Text, Font, box, color, flags);
        }

        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -4, -4), color, fill);
    }
}

internal sealed class ToggleSwitch : CheckBox
{
    public ToggleSwitch()
    {
        Size = new Size(47, 28);
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Color background = Parent?.BackColor ?? Ui.Canvas;
        e.Graphics.Clear(background);
        int height = LogicalToDeviceUnits(22);
        var track = new Rectangle(1, (Height - height) / 2, Width - 2, height);
        Ui.PaintSurface(e.Graphics, track, Checked ? Ui.Purple : Ui.Line, Color.Empty, height / 2);
        int inset = LogicalToDeviceUnits(3);
        int knob = height - inset * 2;
        e.Graphics.FillEllipse(Brushes.White, Checked ? track.Right - knob - inset - 1 : track.Left + inset,
            track.Top + inset, knob, knob);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle);
    }
}
