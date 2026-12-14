using System.Security.Principal;
using System.ServiceProcess;

namespace ControlTime;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
#if NETFRAMEWORK
        System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;
#endif
        string option = args.Length == 1 ? args[0] : "";
        if (option == "--service")
        {
            ServiceBase.Run(new ControlService());
            return;
        }

#if NETFRAMEWORK
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
#else
        ApplicationConfiguration.Initialize();
#endif
        if (option == "--setup")
        {
            SetUp();
            return;
        }

        using var instance = new Mutex(true, @"Local\ControlTimeDashboard", out bool first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ControlTimeShow");
        if (first)
            Application.Run(new Dashboard(option == "--tray", show));
        else if (option != "--tray")
            show.Set();
    }

    private static void SetUp()
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
        {
            MessageBox.Show("Запустите первоначальную настройку от имени администратора Windows.", "ControlTime");
            return;
        }

        try
        {
            var existing = Storage.ReadProfile();
            if (existing is not null && MessageBox.Show(
                    "Заменить текущий пароль ControlTime? Расписание и оставшееся время сохранятся.",
                    "ControlTime", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            using var form = new PasswordForm("Настройка ControlTime", "Сохранить", setup: true)
            {
                StartPosition = FormStartPosition.CenterScreen
            };
            if (form.ShowDialog() != DialogResult.OK)
                return;

            var settings = existing?.Settings ?? Storage.ReadLegacySettings() ??
                new Settings([], [], Guid.Empty, TimeZoneInfo.Local.Id);
            Storage.InitializePrivateDirectory();
            Storage.Save(new Profile(settings, ParentPassword.Create(form.TakePassword())));
            Storage.Save(Attempts.Empty);
            MessageBox.Show("Пароль сохранён. Откройте ControlTime из меню «Пуск», чтобы изменить расписание.",
                "ControlTime");
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, "ControlTime", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
