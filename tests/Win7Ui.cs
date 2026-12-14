// Compile with the Windows .NET Framework compiler and load the installed Win7 executable.
// The disposable service profile and test password come from ServiceChecks.ps1.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

internal static class Win7Ui
{
    private static IEnumerable<Control> VisibleChildren(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            if (!child.Visible) continue;
            yield return child;
            foreach (var nested in VisibleChildren(child)) yield return nested;
        }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        Console.InputEncoding = new System.Text.UTF8Encoding(false);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        var type = Assembly.LoadFrom(args[0]).GetType("ControlTime.Dashboard", true);
        using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (var form = (Form)Activator.CreateInstance(type, false, signal))
        using (var timer = new System.Windows.Forms.Timer { Interval = 200 })
        {
            var elapsed = Stopwatch.StartNew();
            int step = 0;
            timer.Tick += delegate
            {
                if (elapsed.Elapsed.TotalSeconds > 45)
                {
                    Console.Error.WriteLine("Timed out in Win7 save dialog at step " + step);
                    Environment.Exit(1);
                }
                var controls = VisibleChildren(form).ToArray();
                if (step == 0)
                {
                    var open = controls.OfType<Button>().Single(b => b.Text == "Сценарии");
                    if (!open.Enabled) return;
                    open.PerformClick();
                    step++;
                }
                else if (step == 1)
                {
                    var daily = controls.OfType<RadioButton>().Single(b => b.Text == "Дневной лимит");
                    if (!daily.Checked) throw new Exception("Saved daily mode was not selected");
                    var amount = controls.OfType<NumericUpDown>().Single();
                    if (amount.Value != 100) throw new Exception("Unexpected initial daily budget");
                    amount.Value = 95;
                    var save = controls.OfType<Button>().Single(b => b.Text == "Сохранить");
                    step++;
                    form.BeginInvoke(new Action(save.PerformClick));
                }
                else if (step == 2)
                {
                    var prompt = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Text == "Применить настройки");
                    if (prompt == null) return;
                    var fields = VisibleChildren(prompt).ToArray();
                    fields.OfType<TextBox>().Single().Text = Console.ReadLine();
                    step++;
                    fields.OfType<Button>().Single(b => b.Text == "Сохранить").PerformClick();
                }
                else if (controls.Any(c => c.Text == "Настройки сохранены."))
                {
                    timer.Stop();
                    Application.Exit();
                }
            };
            timer.Start();
            Application.Run(form);
        }
    }
}
